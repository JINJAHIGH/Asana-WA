using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// One router per application. No page text, URLs, account identifiers or Web tags
// are written to disk by the router. Windows owns the actual notification history.
internal sealed class NotificationBridge : IDisposable
{
    sealed class Item
    {
        internal readonly string Id = Guid.NewGuid().ToString("N").Substring(0, 16);
        internal readonly DateTime Created = DateTime.UtcNow;
        internal BrowserTab Tab;
        internal string Workspace;
        internal CoreWebView2Notification Web;
        internal string Tag;
        internal EventHandler<object> CloseHandler;
        internal bool Shown;
        internal bool Unread { get { return Tab != null && Web == null; } }
    }

    readonly WindowsToasts windows;
    readonly Action<BrowserTab> reveal;
    readonly Dictionary<string, Item> active = new Dictionary<string, Item>();
    readonly Timer expiry = new Timer { Interval = 60000 };
    sealed class Inbox
    {
        internal readonly HashSet<BrowserTab> Marked = new HashSet<BrowserTab>();
        internal DateTime LastWeb;
        internal DateTime? Pending;
        internal bool RecentWeb { get { return (DateTime.UtcNow - LastWeb).TotalSeconds < 6; } }
    }
    readonly Timer debounce = new Timer { Interval = 250 };
    readonly Dictionary<BrowserTab, DateTime> loaded = new Dictionary<BrowserTab, DateTime>();
    readonly Dictionary<BrowserTab, string> workspaces = new Dictionary<BrowserTab, string>();
    readonly Dictionary<string, Inbox> inboxes = new Dictionary<string, Inbox>();
    bool unreadEnabled;
    readonly string option = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Asana-WA", "notify-unread.enabled");

    internal int Received { get; private set; }
    internal int Submitted { get; private set; }
    internal int UnreadSubmitted { get; private set; }
    internal int Failures { get; private set; }
    internal int Clicks { get; private set; }
    internal int MarkChanges { get; private set; }
    internal int ActiveCount { get { return active.Count; } }
    internal string LastId { get; private set; }
    internal bool UnreadEnabled
    {
        get { return unreadEnabled; }
        set {
            unreadEnabled = value;
            if (!value) foreach (string key in inboxes.Keys) CancelUnread(key);
        }
    }

    internal NotificationBridge(Action<BrowserTab> show)
    {
        reveal = show;
        windows = new WindowsToasts(Clicked, id => Finish(id, true), Failed);
        unreadEnabled = !Program.TestMode && File.Exists(option);
        debounce.Tick += delegate {
            debounce.Stop();
            foreach (var pair in inboxes.ToArray()) {
                var inbox = pair.Value;
                if (!inbox.Pending.HasValue) continue;
                if (inbox.Pending.Value > DateTime.UtcNow) { debounce.Start(); continue; }
                inbox.Pending = null;
                var source = inbox.Marked.FirstOrDefault(IsLive);
                if (source != null && UnreadEnabled && !inbox.RecentWeb)
                    Submit(new Item { Tab = source, Workspace = pair.Key }, "Asana の受信トレイ",
                        "新着マークが付きました。クリックして受信トレイを確認してください。", false, false, false);
            }
        };
        expiry.Tick += delegate {
            var limit = DateTime.UtcNow.AddHours(-72);
            foreach (var item in active.Values.Where(i => i.Created < limit).ToArray()) Finish(item.Id, true);
        };
        expiry.Start();
    }

    internal static bool Trusted(string url)
    {
        Uri uri;
        return Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps &&
            uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
            uri.Host == (Program.TestMode ? "tests.asana-wa.invalid" : "app.asana.com");
    }

    static bool IsLive(BrowserTab tab)
    {
        return !tab.Closed && !tab.Crashed && !tab.Owner.IsDisposed && tab.View.CoreWebView2 != null &&
            Trusted(tab.View.CoreWebView2.Source);
    }

    internal void AddMenuItems(ContextMenuStrip menu)
    {
        var toggle = new ToolStripMenuItem("受信トレイの新着マークを通知");
        menu.Opening += delegate { toggle.Checked = UnreadEnabled; };
        toggle.Click += delegate {
            bool enable = !UnreadEnabled;
            if (enable && MessageBox.Show("Asana のタイトルに新着マーク（●）が付いたときに、本文を含まない通知を出します。\n" +
                "ブラウザー通知の種類別設定とは独立して動作し、マークが残っている間の追加通知はありません。\nこの端末で有効にしますか？",
                "Asana WebApp", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try {
                if (!Program.TestMode) {
                    if (enable) { Directory.CreateDirectory(Path.GetDirectoryName(option)); File.WriteAllText(option, "1"); }
                    else File.Delete(option);
                }
                UnreadEnabled = enable;
            }
            catch (IOException) { SaveError(); }
            catch (UnauthorizedAccessException) { SaveError(); }
        };
        menu.Items.Add(toggle);
        menu.Items.Add("Windows通知を試験", null, delegate {
            if (!TestWindowsNotification()) MessageBox.Show(Status(), "Asana WebApp");
        });
        menu.Items.Add("通知について", null, delegate { MessageBox.Show(Status(), "Asana WebApp"); });
    }

    static void SaveError() { MessageBox.Show("通知設定を保存できませんでした。", "Asana WebApp"); }

    string Status()
    {
        string setting = windows.Setting;
        return "Windows 通知　" + (setting == "Enabled" ? "有効" : setting) +
            "\n今回の起動中の集計" + (Program.TestMode ? "（試験ページ）" : "") +
            "\nWeb 通知　受信 " + Received + " 件　Windows 送信 " + Submitted + " 件" +
            "\n新着マーク　" + (UnreadEnabled ? "有効" : "無効") + "　検出 " + MarkChanges + " 回　Windows 送信 " + UnreadSubmitted + " 件" +
            "\n通知クリック " + Clicks + " 件　送信失敗 " + Failures + " 件（直接試験を含む）" +
            (windows.FailureReason == null ? "" : "\n" + windows.FailureReason) +
            "\n\n送信数は Windows への表示要求です。応答不可などでバナーが出ない場合があります。" +
            "\nAsana のブラウザー通知にはサイトの許可が必要です。WebView2 は Web Push 非対応です。" +
            "\n画面を閉じても常駐します。完全終了中やスリープ中は受信できません。";
    }

    internal bool TestWindowsNotification()
    {
        return Submit(new Item(), "Asana WebApp 通知試験", "Windows への直接送信テストです。", false, false, false);
    }

    // Use the workspace route shared by Home, Inbox and task pages. Unknown
    // routes share a single fallback group and never supply a click destination.
    internal static string Workspace(string url)
    {
        Uri uri;
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return "";
        return System.Text.RegularExpressions.Regex.Match(uri.AbsolutePath, @"\A/1/([0-9]+)(?:/|\z)").Groups[1].Value;
    }

    Inbox Track(BrowserTab tab, out string key)
    {
        key = Workspace(tab.View.CoreWebView2.Source);
        string old;
        if (workspaces.TryGetValue(tab, out old) && old != key) Forget(tab);
        workspaces[tab] = key;
        Inbox inbox;
        if (!inboxes.TryGetValue(key, out inbox)) inboxes.Add(key, inbox = new Inbox());
        return inbox;
    }

    // A newly opened page can already contain unread items. Signal only a
    // clear -> marked transition across tabs displaying the same workspace.
    internal void ObserveTitle(BrowserTab tab, string title)
    {
        if (!IsLive(tab) || String.IsNullOrWhiteSpace(title)) return;
        string key;
        var inbox = Track(tab, out key);
        DateTime since;
        bool baseline = !loaded.TryGetValue(tab, out since);
        if (baseline) loaded[tab] = DateTime.UtcNow;
        if (!title.StartsWith("● ", StringComparison.Ordinal)) {
            Unmark(tab, key);
            return;
        }
        if (!inbox.Marked.Add(tab) || inbox.Marked.Count > 1 || baseline || (DateTime.UtcNow - since).TotalSeconds < 5) return;
        MarkChanges++;
        if (UnreadEnabled && !inbox.RecentWeb) {
            inbox.Pending = DateTime.UtcNow.AddMilliseconds(2500);
            debounce.Start();
        }
    }

    void CancelUnread(string key)
    {
        inboxes[key].Pending = null;
        foreach (var item in active.Values.Where(i => i.Unread && i.Workspace == key).ToArray()) Finish(item.Id, false);
    }

    void Unmark(BrowserTab tab, string key)
    {
        var marked = inboxes[key].Marked;
        if (!marked.Remove(tab)) return;
        var alternate = marked.FirstOrDefault(IsLive);
        if (alternate == null) { CancelUnread(key); return; }
        foreach (var item in active.Values.Where(i => i.Unread && i.Tab == tab)) item.Tab = alternate;
    }

    internal void Forget(BrowserTab tab)
    {
        loaded.Remove(tab);
        string key;
        if (workspaces.TryGetValue(tab, out key)) {
            workspaces.Remove(tab);
            Unmark(tab, key);
            if (!workspaces.ContainsValue(key)) inboxes.Remove(key);
        }
        foreach (var item in active.Values.Where(i => i.Tab == tab).ToArray()) Finish(item.Id, false);
    }

    internal void Receive(CoreWebView2NotificationReceivedEventArgs e, BrowserTab tab)
    {
        e.Handled = true;
        if (!Trusted(e.SenderOrigin) || !IsLive(tab)) return;
        Received++;
        Program.Log("notification-received");
        string key;
        Track(tab, out key).LastWeb = DateTime.UtcNow;
        CancelUnread(key);
        var web = e.Notification;
        var item = new Item { Web = web, Tab = tab, Tag = web.Tag, Workspace = key };
        var replaced = String.IsNullOrEmpty(item.Tag) ? null : active.Values.FirstOrDefault(i => i.Tag == item.Tag && i.Workspace == key);
        bool quietUpdate = replaced != null && !web.ShouldRenotify;
        if (replaced != null) Finish(replaced.Id, true);
        item.CloseHandler = delegate { Finish(item.Id, false); };
        web.CloseRequested += item.CloseHandler;
        Submit(item, web.Title, web.Body, web.IsSilent || quietUpdate, web.RequiresInteraction, quietUpdate);
    }

    bool Submit(Item item, string title, string body, bool silent, bool requireInteraction, bool quietUpdate)
    {
        if (active.Count >= 64) Finish(active.Values.OrderBy(i => i.Created).First().Id, true);
        active.Add(item.Id, item);
        if (!windows.Show(item.Id, Clean(title, 256, "Asana WebApp"), Clean(body, 2048, "新しい通知があります。"),
                          silent, requireInteraction, null, quietUpdate)) {
            Failed(item.Id);
            return false;
        }
        LastId = item.Id;
        if (item.Web != null) {
            Submitted++;
            // WinRT accepted the request. The OS may still suppress the banner.
            item.Shown = Report(item.Web.ReportShown);
            Program.Log("web-submitted");
        } else if (item.Unread) {
            UnreadSubmitted++;
            Program.Log("unread-submitted");
        } else Program.Log("windows-submitted");
        return true;
    }

    static string Clean(string value, int limit, string fallback)
    {
        if (String.IsNullOrWhiteSpace(value)) return fallback;
        var result = new System.Text.StringBuilder();
        for (int i = 0; i < value.Length && result.Length < limit; ++i) {
            char c = value[i];
            if (Char.IsSurrogatePair(value, i)) { result.Append(c).Append(value[++i]); continue; }
            if (Char.IsSurrogate(c) || c >= '\ufffe' || (c < ' ' && c != '\n' && c != '\t' && c != '\r')) continue;
            result.Append(c);
        }
        return result.Length == 0 ? fallback : result.ToString();
    }

    static bool Report(Action action)
    {
        try { action(); return true; }
        catch (InvalidOperationException) { }
        catch (COMException) { }
        Program.Log("notification-report-unavailable");
        return false;
    }

    internal void Clicked(string id)
    {
        Item item;
        if (!active.TryGetValue(id, out item)) return;
        Clicks++;
        Program.Log("notification-clicked");
        if (item.Tab == null) reveal(null);
        else if (IsLive(item.Tab) && Workspace(item.Tab.View.CoreWebView2.Source) == item.Workspace) {
            reveal(item.Tab);
            if (item.Unread) item.Tab.Owner.OpenInbox(item.Tab);
            if (item.Shown) Report(item.Web.ReportClicked);
        }
        // WebView2 considers the click terminal. Reporting dismissal again is invalid.
        Finish(id, false);
    }

    void Failed(string id)
    {
        if (!active.ContainsKey(id)) return;
        Failures++;
        Program.Log("notification-failed");
        Finish(id, true);
    }

    void Finish(string id, bool reportClose)
    {
        Item item;
        if (!active.TryGetValue(id, out item)) return;
        active.Remove(id);
        windows.Remove(id);
        if (item.Web == null) return;
        Report(delegate { item.Web.CloseRequested -= item.CloseHandler; });
        if (reportClose && item.Shown && !item.Tab.Closed) Report(item.Web.ReportClosed);
    }

    public void Dispose()
    {
        expiry.Dispose();
        debounce.Dispose();
        foreach (var id in active.Keys.ToArray()) Finish(id, false);
        windows.Dispose();
    }
}
