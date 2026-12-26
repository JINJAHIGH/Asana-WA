using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal sealed partial class BrowserTab
{
    internal string TaskCaption, TaskPage, LastVisit;
    internal int ReadVersion;
}

internal sealed partial class BrowserForm
{
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
    static readonly string Mark = "data:image/png;base64," + Convert.ToBase64String(ResourceBytes("app.notification-color.png"));
    static readonly string FeatureScript = ResourceText("features.js").Replace("__ICON__", Mark)
        .Replace("__ORIGIN__", Program.TestMode ? "https://tests.asana-wa.invalid" : "https://app.asana.com");
    static byte[] ResourceBytes(string name)
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var bytes = new MemoryStream()) { stream.CopyTo(bytes); return bytes.ToArray(); }
    }
    static string ResourceText(string name)
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
    }

    void InstallFeatures()
    {
        ApplyTabLayout(session.Data.Settings.vertical, session.Data.Settings.compact);
        Activated += delegate {
            if (closing || IsDisposed) return;
            BeginInvoke(new Action(delegate {
                if (closing || IsDisposed || !Visible || hubView != null) return;
                if (selected != null) RecordVisit(selected);
                CheckClipboard();
            }));
        };
        FormClosed += delegate { CloseHub(); };
    }

    internal void ChangeLayout(bool vertical, bool compact)
    {
        var o = session.Data.Settings;
        var next = new Options { vertical = vertical, compact = compact && vertical, clipboard = o.clipboard,
            history = o.history, privacy = o.privacy, autoName = o.autoName };
        try { SaveSettings(next); }
        catch (InvalidOperationException error) { MessageBox.Show(this, error.Message, "Asana WebApp"); }
    }

    void SaveSettings(Options options)
    {
        session.Data.Update(options);
        session.Notifications.Privacy = options.privacy;
        foreach (var form in session.Windows.ToArray()) {
            if (form.closing || form.IsDisposed) continue;
            if (form.verticalTabs != options.vertical || form.compactTabs != (options.compact && options.vertical))
                form.ApplyTabLayout(options.vertical, options.compact);
            if (!options.clipboard) form.HideClipboard();
            foreach (var tab in form.tabs) form.RefreshTabName(tab);
        }
    }

    static bool Live(BrowserTab tab)
    {
        return !tab.Closed && !tab.ClosePending && !tab.Crashed && !tab.Owner.closing && !tab.Owner.IsDisposed &&
            !tab.View.IsDisposed && tab.View.CoreWebView2 != null;
    }

    void AttachFeatures(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;
        core.DOMContentLoaded += delegate { InstallPageTools(tab); };
        core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs args) {
            if (args.IsSuccess) InstallPageTools(tab);
        };
        core.SourceChanged += delegate(object sender, CoreWebView2SourceChangedEventArgs args) {
            if (!Live(tab)) return;
            tab.ReadVersion++;
            tab.TaskCaption = tab.TaskPage = null;
            tab.Owner.RefreshTabName(tab);
            if (!args.IsNewDocument) ReadTask(tab);
        };
        core.WebMessageReceived += async delegate(object sender, CoreWebView2WebMessageReceivedEventArgs args) {
            try {
                if (!Live(tab) || !NotificationBridge.Trusted(core.Source) || !NotificationBridge.Trusted(args.Source)) return;
                string signal = args.WebMessageAsJson;
                if (signal == "\"awa.task\"") ReadTask(tab);
                else if (signal == "\"awa.templates\"" && tab.Owner.selected == tab && tab.Owner.Visible &&
                    await core.ExecuteScriptAsync("window.__asanaWaPageTools?.hasTarget()") == "true" &&
                    Live(tab) && tab.Owner.selected == tab) tab.Owner.ShowHub("templates", tab);
            } catch (Exception e) { Program.Log("page-tools " + e.GetType().Name); }
        };
    }

    static async void InstallPageTools(BrowserTab tab)
    {
        if (!Live(tab)) return;
        try {
            var core = tab.View.CoreWebView2;
            if (NotificationBridge.Trusted(core.Source)) await core.ExecuteScriptAsync(FeatureScript);
        } catch (Exception e) { Program.Log("page-setup " + e.GetType().Name); }
    }

    void DetachFeatures(BrowserTab tab)
    {
        tab.ReadVersion++;
        if (hubTarget == tab) CloseHub();
    }

    static async void ReadTask(BrowserTab tab)
    {
        int read = ++tab.ReadVersion;
        await Task.Delay(260);
        try {
            if (!Live(tab) || read != tab.ReadVersion) return;
            var core = tab.View.CoreWebView2;
            string page = core.Source;
            if (!NotificationBridge.Trusted(page)) return;
            string raw = await core.ExecuteScriptAsync("window.__asanaWaPageTools?.taskName() || ''");
            if (!Live(tab) || read != tab.ReadVersion || core.Source != page || raw.Length > 4096) return;
            var text = Json.Deserialize<string>(raw);
            tab.TaskCaption = String.IsNullOrWhiteSpace(text) ? null : text.Trim();
            tab.TaskPage = page;
            tab.Owner.RefreshTabName(tab);
            tab.Owner.RecordVisit(tab);
        } catch (Exception e) { Program.Log("task-read " + e.GetType().Name); }
    }

    internal static string ShortTitle(string raw, string task, bool auto)
    {
        raw = raw ?? "";
        if (!auto) return raw;
        var prefix = raw.StartsWith("●", StringComparison.Ordinal) ? "● " : "";
        if (!String.IsNullOrWhiteSpace(task)) return prefix + task;
        var m = Regex.Match(raw, @"(?:受信トレイ|Inbox)\s+[-–]\s+(.+)\s+[-–]\s+Asana\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return m.Success ? prefix + m.Groups[1].Value.Trim() : raw;
    }

    internal void RefreshTabName(BrowserTab tab)
    {
        if (!Live(tab)) return;
        var core = tab.View.CoreWebView2;
        var raw = core.DocumentTitle;
        string text = ShortTitle(raw, core.Source == tab.TaskPage ? tab.TaskCaption : null,
            session.Data.Settings.autoName && NotificationBridge.Trusted(core.Source));
        if (String.IsNullOrWhiteSpace(text)) return;
        tab.Header.Text = text;
        tab.Header.AccessibleName = text;
        titles.SetToolTip(tab.Header, text);
    }

    BrowserTab visited;
    internal void OnTabSelected(BrowserTab tab)
    {
        if (visited != tab) {
            visited = tab;
            tab.LastVisit = null;
        }
        RecordVisit(tab);
    }

    void RecordVisit(BrowserTab tab)
    {
        if (!session.Data.Settings.history || tab != selected || !Visible || !Live(tab) || String.IsNullOrEmpty(tab.TaskCaption)) return;
        if (tab.TaskPage != tab.View.CoreWebView2.Source || !IsTaskPage(tab.TaskPage)) return;
        string key = tab.TaskPage + "\n" + tab.TaskCaption;
        if (tab.LastVisit == key) return;
        try {
            session.Data.Record(tab.TaskCaption, tab.TaskPage);
            tab.LastVisit = key;
        } catch (InvalidOperationException e) { historyWarning = e.Message; }
    }

    internal static bool IsTaskPage(string page)
    {
        string url = AsanaLink(page);
        if (url == null) return false;
        string path = new Uri(url).AbsolutePath;
        return Regex.IsMatch(path, @"\A/1/[0-9]+/(?:[^/]+/)*(?:task|item)/[0-9]+(?:/|$)|\A/0/[0-9]+/[0-9]+(?:/|$)");
    }

    internal static string AsanaLink(string value)
    {
        if (String.IsNullOrWhiteSpace(value) || value.Length > 4096) return null;
        string text = value.Trim();
        if (!Regex.IsMatch(text, @"\Ahttps://app\.asana\.com(?::443)?(?:/|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            text.Contains("\\") || text.Any(c => Char.IsControl(c) || Char.IsWhiteSpace(c))) return null;
        Uri url;
        if (!Uri.TryCreate(text, UriKind.Absolute, out url) || !url.IsDefaultPort ||
            url.Host != "app.asana.com" || !String.IsNullOrEmpty(url.UserInfo)) return null;
        return url.AbsoluteUri;
    }

    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    Panel clipboardBar;
    string offered;
    void CheckClipboard()
    {
        if (Program.TestMode || !session.Data.Settings.clipboard) return;
        uint sequence = GetClipboardSequenceNumber();
        if (session.ClipboardSequence == sequence && sequence != 0) return;
        foreach (var form in session.Windows.ToArray()) form.HideClipboard();
        try {
            if (!Clipboard.ContainsText(TextDataFormat.UnicodeText)) return;
            var link = AsanaLink(Clipboard.GetText(TextDataFormat.UnicodeText));
            if (link == null || sequence != GetClipboardSequenceNumber()) return;
            session.ClipboardSequence = sequence;
            OfferLink(link);
        } catch (ExternalException) { }
    }

    void HideClipboard()
    {
        offered = null;
        if (clipboardBar != null) { clipboardBar.Dispose(); clipboardBar = null; }
    }

    internal void OfferLink(string link)
    {
        HideClipboard();
        if ((offered = AsanaLink(link)) == null) return;
        var bar = clipboardBar = new Panel { Dock = DockStyle.Top, Height = TabPx(45), BackColor = Color.FromArgb(239,244,255),
            Padding = new Padding(TabPx(12),TabPx(6),TabPx(8),TabPx(6)) };
        var prompt = new Label { Dock = DockStyle.Fill, Font = new Font("Yu Gothic UI", 10), AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(28,58,112), Text = "クリップボードの Asana リンクを開きますか？" };
        var open = new Button { Text = "開く", Dock = DockStyle.Right, Width = TabPx(76), FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White, BackColor = Color.FromArgb(42,102,218), Font = new Font("Yu Gothic UI", 10) };
        var dismiss = new Button { Text = "×", AccessibleName = "リンクの提案を閉じる", Dock = DockStyle.Right,
            Width = TabPx(36), FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 13) };
        open.FlatAppearance.BorderSize = dismiss.FlatAppearance.BorderSize = 0;
        open.Click += async delegate { string url = offered; HideClipboard(); await OpenLink(url); };
        dismiss.Click += delegate { HideClipboard(); };
        bar.Controls.Add(prompt); bar.Controls.Add(open); bar.Controls.Add(dismiss);
        Controls.Add(bar); Controls.SetChildIndex(bar, 1);
    }

    async Task OpenLink(string url)
    {
        url = AsanaLink(url);
        if (url == null || closing || windowClosePending || session.Exiting || environment == null) return;
        try {
            var tab = await CreateTab(true);
            if (tab != null && Live(tab)) tab.View.CoreWebView2.Navigate(url);
        } catch (Exception) {
            if (!IsDisposed && !closing) MessageBox.Show(this, "リンクを開けませんでした。", "Asana WebApp");
        }
    }
}
