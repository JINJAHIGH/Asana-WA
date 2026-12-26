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
        internal string Story;
        internal CoreWebView2Notification Web;
        internal string Tag;
        internal EventHandler<object> CloseHandler;
        internal bool Shown;
        internal bool Unread { get { return Tab != null && Web == null && Story == null; } }
    }

    readonly WindowsToasts windows;
    readonly Action<BrowserTab> reveal;
    readonly Dictionary<string, Item> active = new Dictionary<string, Item>();
    readonly Timer expiry = new Timer { Interval = 60000 };
    sealed class Inbox
    {
        internal readonly HashSet<BrowserTab> Marked = new HashSet<BrowserTab>();
        internal DateTime LastWeb;
        internal DateTime LastStory;
        internal InboxReader Reader;
        internal DateTime? Pending;
        internal bool RecentWeb { get { return (DateTime.UtcNow - LastWeb).TotalSeconds < 6; } }
    }
    readonly Timer debounce = new Timer { Interval = 250 };
    readonly Dictionary<BrowserTab, DateTime> loaded = new Dictionary<BrowserTab, DateTime>();
    readonly Dictionary<BrowserTab, string> workspaces = new Dictionary<BrowserTab, string>();
    readonly Dictionary<string, Inbox> inboxes = new Dictionary<string, Inbox>();
    bool unreadEnabled, storiesEnabled;
    readonly string option, storiesOption;
    readonly StoragePaths paths;

    internal int Received { get; private set; }
    internal int Submitted { get; private set; }
    internal int UnreadSubmitted { get; private set; }
    internal int StorySubmitted { get; private set; }
    internal int Failures { get; private set; }
    internal int Clicks { get; private set; }
    internal int MarkChanges { get; private set; }
    internal int ActiveCount { get { return active.Count; } }
    internal string LastId { get; private set; }
    internal bool Privacy { get; set; }
    internal bool UnreadEnabled
    {
        get { return unreadEnabled; }
        set {
            unreadEnabled = value;
            if (!value) foreach (string key in inboxes.Keys) CancelUnread(key);
        }
    }

    internal NotificationBridge(StoragePaths paths, Action<BrowserTab> show)
    {
        this.paths = paths;
        option = Path.Combine(paths.Settings, "notify-unread.enabled");
        storiesOption = Path.Combine(paths.Settings, "notify-stories.enabled");
        reveal = show;
        windows = new WindowsToasts(Clicked, id => Finish(id, true), Failed);
        unreadEnabled = !Program.TestMode && !paths.Unavailable && File.Exists(option);
        storiesEnabled = !Program.TestMode && !paths.Unavailable && File.Exists(storiesOption);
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

    internal void AddMenuItems(ContextMenuStrip menu, bool includeTools = true)
    {
        var stories = new ToolStripMenuItem("受信トレイの新着を本文付きで個別通知");
        menu.Opening += delegate { stories.Checked = storiesEnabled; };
        stories.Click += delegate {
            bool enable = !storiesEnabled;
            if (enable && MessageBox.Show("ログイン中の受信トレイをバックグラウンドで開き、新しい投稿のタスク名と本文をWindowsに通知します。\n" +
                "Windowsの履歴やロック画面に本文が表示されることがあります。Asanaのブラウザー通知の種類別設定とは独立して動作します。\n" +
                "受信トレイの表示により新着マークが消える場合があります。この端末で有効にしますか？",
                "Asana WebApp", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!SaveOption(storiesOption, enable)) return;
            SetStoriesEnabled(enable);
        };
        menu.Items.Add(stories);
        var toggle = new ToolStripMenuItem("受信トレイの新着マークを通知");
        menu.Opening += delegate { toggle.Checked = UnreadEnabled; };
        toggle.Click += delegate {
            bool enable = !UnreadEnabled;
            if (enable && MessageBox.Show("Asana のタイトルに新着マーク（●）が付いたときに、本文を含まない通知を出します。\n" +
                "ブラウザー通知の種類別設定とは独立して動作し、マークが残っている間の追加通知はありません。\nこの端末で有効にしますか？",
                "Asana WebApp", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (SaveOption(option, enable)) UnreadEnabled = enable;
        };
        menu.Items.Add(toggle);
        if (!includeTools) return;
        menu.Items.Add("Windows通知を試験", null, delegate {
            if (!TestWindowsNotification()) MessageBox.Show(Status(), "Asana WebApp");
        });
        menu.Items.Add("通知について", null, delegate { MessageBox.Show(Status(), "Asana WebApp"); });
    }

    bool SaveOption(string path, bool enable)
    {
        if (Program.TestMode) return true;
        if (paths.Unavailable) { MessageBox.Show(paths.Warning, "Asana WebApp"); return false; }
        try {
            if (enable) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, "1"); }
            else File.Delete(path);
            return true;
        } catch (IOException) { }
          catch (UnauthorizedAccessException) { }
        MessageBox.Show("通知設定を保存できませんでした。", "Asana WebApp");
        return false;
    }

    void SetStoriesEnabled(bool enable)
    {
        storiesEnabled = enable;
        foreach (var key in inboxes.Keys.ToArray()) {
            var inbox = inboxes[key];
            if (enable) StartReader(key, inbox);
            else if (inbox.Reader != null) { inbox.Reader.Dispose(); inbox.Reader = null; }
        }
        if (!enable)
            foreach (var item in active.Values.Where(i => i.Story != null).ToArray()) Finish(item.Id, false);
    }

    BrowserTab FindTab(string key)
    {
        return workspaces.Where(p => p.Value == key).Select(p => p.Key)
            .FirstOrDefault(tab => IsLive(tab) && Workspace(tab.View.CoreWebView2.Source) == key);
    }

    void StartReader(string key, Inbox inbox)
    {
        if (!storiesEnabled || key == "" || Program.TestMode || inbox.Reader != null) return;
        inbox.Reader = new InboxReader(() => FindTab(key), DeliverStory);
    }

    internal void DeliverStory(BrowserTab tab, string url, InboxMessage message)
    {
        if ((!storiesEnabled && !Program.TestMode) || !IsLive(tab) ||
            !InboxReader.ValidStory(url, message.Path) || Workspace(tab.View.CoreWebView2.Source) != Workspace(url)) return;
        string key;
        var inbox = Track(tab, out key);
        CancelUnread(key);
        if (active.Values.Any(item => item.Story == message.Path)) return;
        // A different browser notification in the same workspace must not
        // suppress an entire burst of inbox stories.
        if (inbox.RecentWeb && active.Values.Any(item => item.Web != null && item.Workspace == key &&
            (DateTime.UtcNow - item.Created).TotalSeconds < 6 && Matches(item.Web, message))) return;
        inbox.LastStory = DateTime.UtcNow;
        Submit(new Item { Tab = tab, Story = message.Path, Workspace = key }, message.Title, message.Body, false, false, false);
    }

    static bool Matches(CoreWebView2Notification web, InboxMessage message)
    {
        try { return web.Title == message.Title && web.Body == message.Body; }
        catch (InvalidOperationException) { return false; }
        catch (COMException) { return false; }
    }

    internal string Status()
    {
        string setting = windows.Setting;
        string readers = String.Join("、", inboxes.Values.Where(i => i.Reader != null).Select(i => i.Reader.Status));
        return "Windows 通知　" + (setting == "Enabled" ? "有効" : setting) +
            "\nプライバシーモード　" + (Privacy ? "オン" : "オフ") +
            "\n今回の起動中の集計" + (Program.TestMode ? "（試験ページ）" : "") +
            "\n本文付き個別通知　" + (!storiesEnabled ? "無効" : readers == "" ? "ログイン待ち" : readers) +
            "　Windows 送信 " + StorySubmitted + " 件" +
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
        StartReader(key, inbox);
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
        if (UnreadEnabled && !inbox.RecentWeb && (DateTime.UtcNow - inbox.LastStory).TotalSeconds > 6) {
            inbox.Pending = DateTime.UtcNow.AddMilliseconds(inbox.Reader == null ? 2500 : 9500);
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
            if (!workspaces.ContainsValue(key)) {
                if (inboxes[key].Reader != null) inboxes[key].Reader.Dispose();
                inboxes.Remove(key);
            }
        }
        foreach (var item in active.Values.Where(i => i.Tab == tab).ToArray()) {
            var alternate = item.Story == null ? null : FindTab(item.Workspace);
            if (alternate != null) item.Tab = alternate;
            else Finish(item.Id, false);
        }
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
        if (Privacy) {
            title = "Asana WebApp";
            body = "新しい通知があります。";
        }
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
        } else if (item.Story != null) {
            StorySubmitted++;
            Program.Log("story-submitted");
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
            if (item.Unread || item.Story != null) item.Tab.Owner.OpenInbox(item.Tab, item.Story);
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
        foreach (var inbox in inboxes.Values) if (inbox.Reader != null) inbox.Reader.Dispose();
        foreach (var id in active.Keys.ToArray()) Finish(id, false);
        windows.Dispose();
    }
}
