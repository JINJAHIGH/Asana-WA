using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed class InboxMessage
{
    internal string Path, Title, Body;
    internal bool Recent;
}

// Exactly one hidden, non-interactive inbox per open workspace. This view uses
// the same browser environment as the user's tabs, never credentials or an API.
internal sealed class InboxReader : IDisposable
{
    readonly Func<BrowserTab> source;
    readonly Action<BrowserTab, string, InboxMessage> deliver;
    readonly Timer timer = new Timer { Interval = 1800 };
    readonly InboxDelta delta = new InboxDelta();
    sealed class Pending
    {
        internal string Path;
        internal DateTime Expires;
    }
    readonly Queue<Pending> waiting = new Queue<Pending>();
    Form host;
    WebView2 reader;
    string inboxUrl;
    DateTime opened, nextIdentityCheck;
    bool disposed, busy, failed;
    internal bool Ready { get; private set; }
    internal string Status { get; private set; }
    static readonly string Script = LoadScript();

    static string LoadScript()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("inbox.js"))
        using (var text = new StreamReader(stream))
            return text.ReadToEnd().Replace("__ORIGIN__", Program.TestMode ? "https://tests.asana-wa.invalid" : "https://app.asana.com");
    }

    internal InboxReader(Func<BrowserTab> find, Action<BrowserTab, string, InboxMessage> send)
    {
        source = find;
        deliver = send;
        Status = "準備中";
        timer.Tick += Tick;
        timer.Start();
    }

    internal static bool ValidStory(string inbox, string path)
    {
        if (!NotificationBridge.Trusted(inbox) || String.IsNullOrEmpty(path) || path.Length > 180 ||
            !Regex.IsMatch(path, @"\A/1/[0-9]+/inbox/[0-9]+/item/[0-9]+/story/[0-9]+\z")) return false;
        var root = new Uri(inbox);
        return root.Query == "" && root.Fragment == "" &&
            Regex.IsMatch(root.AbsolutePath, @"\A/1/[0-9]+/inbox/[0-9]+/?\z") &&
            path.StartsWith(root.AbsolutePath.TrimEnd('/') + "/item/", StringComparison.Ordinal);
    }

    static bool SamePage(CoreWebView2 core, string inbox)
    {
        return NotificationBridge.Trusted(inbox) && core.Source.TrimEnd('/') == inbox.TrimEnd('/');
    }

    internal static async Task<List<InboxMessage>> ReadAsync(CoreWebView2 core, string inbox)
    {
        var rows = new List<InboxMessage>();
        if (!SamePage(core, inbox)) return rows;
        var result = await Execute(core, Script);
        // The script returns a JSON string containing only numeric paths, ASCII
        // separators and URI-encoded text. No executable strings are constructed.
        if (!SamePage(core, inbox) || result == null || result.Length < 3 || result.Length > 400000 ||
            result[0] != '"' || result[result.Length-1] != '"') return rows;
        var unique = new HashSet<string>();
        foreach (var line in result.Substring(1, result.Length-2).Split(';')) {
            string[] parts = line.Split('|');
            if (parts.Length != 4 || !ValidStory(inbox, parts[0]) || !unique.Add(parts[0]) ||
                parts[1].Length > 2400 || parts[2].Length > 9600) continue;
            var message = new InboxMessage { Path = parts[0], Title = Uri.UnescapeDataString(parts[1]),
                Body = Uri.UnescapeDataString(parts[2]), Recent = parts[3] == "1" };
            if (!String.IsNullOrWhiteSpace(message.Title) && !String.IsNullOrWhiteSpace(message.Body)) rows.Add(message);
            if (rows.Count >= 30) break;
        }
        return rows;
    }

    static async Task<string> Execute(CoreWebView2 core, string script)
    {
        var task = core.ExecuteScriptAsync(script);
        if (!task.IsCompleted && await Task.WhenAny(task, Task.Delay(12000)) != task) throw new TimeoutException();
        return await task;
    }

    internal static async Task<string> LinkAsync(BrowserTab tab)
    {
        if (tab.Closed || tab.Crashed) return null;
        var core = tab.View.CoreWebView2;
        string page = core.Source;
        if (!NotificationBridge.Trusted(page)) return null;
        string json = await Execute(core, @"(() => {
            if (location.origin !== 'https://app.asana.com') return null;
            const workspace = location.pathname.match(/^\/1\/(\d+)\//)?.[1];
            const links = Array.from(document.querySelectorAll('a[href*=""/inbox/""]')).filter(a =>
                a.origin === location.origin && !a.search && !a.hash && !a.username && !a.password &&
                workspace && a.pathname.match(/^\/1\/(\d+)\/inbox\/\d+\/?$/)?.[1] === workspace);
            const nav = links.filter(a => a.closest('nav,[role=navigation],[class*=Sidebar]'));
            const urls = new Set((nav.length ? nav : links).map(a => a.href.replace(/\/$/, '')));
            return urls.size === 1 ? [...urls][0] : null;
        })()");
        if (tab.Closed || tab.Crashed || core.Source != page) return null;
        return BrowserForm.InboxLink(json, page);
    }

    async Task Open(BrowserTab tab, string url)
    {
        CloseView();
        inboxUrl = url;
        host = new Form { ShowInTaskbar = false, Width = 1180, Height = 840 };
        reader = new WebView2 { Width = 1160, Height = 800, Visible = false };
        host.Controls.Add(reader);
        // A hidden top-level parent keeps this reader independent of the lifetime
        // of any detached browser form. Never show, focus or automate this view.
        var handle = host.Handle;
        var view = reader;
        var init = view.EnsureCoreWebView2Async(tab.View.CoreWebView2.Environment);
        if (await Task.WhenAny(init, Task.Delay(30000)) != init) throw new TimeoutException();
        await init;
        if (disposed || view != reader) return;
        var core = view.CoreWebView2;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) {
            if (e.Uri.TrimEnd('/') != url.TrimEnd('/')) { e.Cancel = true; failed = true; }
        };
        core.NavigationCompleted += delegate(object s, CoreWebView2NavigationCompletedEventArgs e) {
            if (!e.IsSuccess) failed = true;
        };
        core.ProcessFailed += delegate { failed = true; };
        core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
        core.DownloadStarting += delegate(object s, CoreWebView2DownloadStartingEventArgs e) { e.Cancel = true; };
        core.PermissionRequested += delegate(object s, CoreWebView2PermissionRequestedEventArgs e) {
            e.SavesInProfile = false;
            e.State = CoreWebView2PermissionState.Deny;
        };
        core.NotificationReceived += delegate(object s, CoreWebView2NotificationReceivedEventArgs e) { e.Handled = true; };
        core.Navigate(url);
        opened = DateTime.UtcNow;
        Status = "読み込み中";
    }

    async Task Poll()
    {
        BrowserTab tab = source();
        if (tab == null || failed) { Retry(); return; }
        if (reader == null || DateTime.UtcNow >= nextIdentityCheck) {
            var url = await LinkAsync(tab);
            if (disposed || tab.Closed) return;
            if (url == null) { Retry(); return; }
            nextIdentityCheck = DateTime.UtcNow.AddSeconds(30);
            if (url != inboxUrl) { await Open(tab, url); return; }
        }
        var core = reader.CoreWebView2;
        if (!SamePage(core, inboxUrl)) {
            if (Ready || (DateTime.UtcNow - opened).TotalSeconds > 30) Retry();
            return;
        }
        var rows = await ReadAsync(core, inboxUrl);
        if (disposed || failed || !SamePage(core, inboxUrl)) return;
        var now = DateTime.UtcNow;
        if (!Ready && rows.Count == 0 && (now - opened).TotalSeconds < 12) return;
        var changes = delta.Observe(rows.Select(r => r.Path).ToList(), rows.Count != 0 && rows.All(r => r.Recent));
        Ready = true;
        Status = rows.Count == 0 ? "一覧待ち" : "受信中";
        while (waiting.Count > 0 && waiting.Peek().Expires < now) waiting.Dequeue();
        foreach (var path in changes) waiting.Enqueue(new Pending { Path = path, Expires = now.AddSeconds(6) });
        if (waiting.Count == 0) return;
        // The mark is used as a mute gate, not as the event ID. Leave time for
        // the independent title and feed updates to arrive in either order.
        tab = source();
        if (tab == null) { waiting.Clear(); return; }
        if (!core.DocumentTitle.StartsWith("● ", StringComparison.Ordinal) &&
            !tab.View.CoreWebView2.DocumentTitle.StartsWith("● ", StringComparison.Ordinal)) return;
        var verified = await LinkAsync(tab);
        if (disposed || failed || tab.Closed || verified == null) return;
        if (verified != inboxUrl || !SamePage(core, verified)) { Retry(); return; }
        while (waiting.Count > 0) {
            var pending = waiting.Dequeue();
            if (pending.Expires < DateTime.UtcNow) continue;
            var message = rows.FirstOrDefault(row => row.Path == pending.Path);
            if (message != null) deliver(tab, verified, message);
        }
    }

    async void Tick(object sender, EventArgs e)
    {
        if (busy || disposed) return;
        busy = true;
        timer.Interval = 1800;
        try { await Poll(); }
        catch (COMException) { Retry(); }
        catch (InvalidOperationException) { Retry(); }
        catch (ArgumentException) { Retry(); }
        catch (UriFormatException) { Retry(); }
        catch (TimeoutException) { Retry(); }
        catch (OperationCanceledException) { Retry(); }
        finally { busy = false; }
    }

    void Retry()
    {
        if (disposed) return;
        CloseView();
        Status = "再接続待ち";
        timer.Interval = 10000;
    }

    void CloseView()
    {
        Ready = failed = false;
        inboxUrl = null;
        delta.Reset();
        waiting.Clear();
        if (host != null) host.Dispose();
        host = null;
        reader = null;
    }

    public void Dispose()
    {
        disposed = true;
        timer.Dispose();
        CloseView();
    }
}
