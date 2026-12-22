using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("Asana WebApp")]
[assembly: AssemblyDescription("非公式Asana専用クライアント")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

internal static class Program
{
    internal static string PayloadDirectory;
    internal static string TestLog;
    internal static bool TestMode;
    internal static EventWaitHandle ShowEvent;
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [STAThread]
    static void Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        TestMode = Array.IndexOf(args, "--test-mode") >= 0;
        if (TestMode) TestLog = Environment.GetEnvironmentVariable("ASANA_WA_TEST_LOG");
        bool first;
        string scope = TestMode ? "Test" : "Main";
        using (var instance = new Mutex(true, "Local\\AsanaWA-" + scope, out first))
        using (ShowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\AsanaWA-Show-" + scope))
        {
        if (!first) { ShowEvent.Set(); Signal(false); return; }
        try
        {
            // The onefile supervisor owns its extraction folder and removes it after exit.
            // Standalone development builds keep one versioned loader, not a folder per run.
            PayloadDirectory = Environment.GetEnvironmentVariable("ASANA_WA_PAYLOAD_DIR") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Asana-WA", "Loader", "1.0.4402.50");
            Directory.CreateDirectory(PayloadDirectory);
            Extract("WebView2Loader.dll");
            if (TestMode) Extract("tabs.html");
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
            {
                string name = new AssemblyName(e.Name).Name;
                if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.WinForms") return null;
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name + ".dll"))
                using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); return Assembly.Load(buffer.ToArray()); }
            };
            Run();
        }
        catch (Exception e)
        {
            Signal(true);
            MessageBox.Show("起動できませんでした。WebView2 Runtimeの有無と実行許可を確認してください。\nエラー: " + e.GetType().Name,
                "Asana WebApp", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Environment.ExitCode = 1;
        }
        finally
        {
            Log("app-exit");
            // Never remove browser-owned profiles or terminate browser processes.
            instance.ReleaseMutex();
        }
        }
    }

    static void Extract(string name)
    {
        using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var buffer = new MemoryStream())
        {
            source.CopyTo(buffer);
            byte[] bytes = buffer.ToArray();
            string path = Path.Combine(PayloadDirectory, name);
            if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes)) return;
            string stage = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(stage, bytes);
            try { if (File.Exists(path)) File.Replace(stage, path, null); else File.Move(stage, path); }
            catch (IOException) { if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes)) throw; }
            finally { if (File.Exists(stage)) File.Delete(stage); }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        CoreWebView2Environment.SetLoaderDllFolderPath(PayloadDirectory);
        string version = CoreWebView2Environment.GetAvailableBrowserVersionString();
        Version parsed;
        if (!Version.TryParse(version, out parsed)) throw new InvalidOperationException("WebView2 Runtimeが必要です");
        Log("runtime " + version);
        using (var app = new BrowserForm()) Application.Run(app);
    }

    internal static void Signal(bool failed)
    {
        string name = Environment.GetEnvironmentVariable("ASANA_WA_READY_EVENT");
        if (String.IsNullOrEmpty(name)) return;
        try { using (var signal = EventWaitHandle.OpenExisting(name + (failed ? "-Failed" : ""))) signal.Set(); }
        catch (WaitHandleCannotBeOpenedException) { }
    }

    internal static void Log(string message)
    {
        // Only synthetic test mode logs structural state, never page text, URLs or cookies.
        if (TestLog != null) try { File.AppendAllText(TestLog, DateTime.UtcNow.ToString("O") + " " + message + Environment.NewLine); } catch (IOException) { }
    }
}

internal sealed class BrowserTab
{
    internal int Id;
    internal WebView2 View;
    internal Panel Header;
    internal Button Select;
    internal bool Closed;
    internal bool ClosePending;
    internal Label Error;
    internal bool Crashed;
}

internal sealed class BrowserForm : Form
{
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    readonly List<BrowserTab> tabs = new List<BrowserTab>();
    readonly FlowLayoutPanel strip = new FlowLayoutPanel();
    readonly Panel content = new Panel();
    readonly Button plus = new Button();
    CoreWebView2Environment environment;
    BrowserTab selected;
    int nextId;
    bool closing;
    bool windowClosePending;
    bool fatal;
    readonly ToolTip titles = new ToolTip();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip appMenu = new ContextMenuStrip();
    readonly System.Windows.Forms.Timer activation = new System.Windows.Forms.Timer();
    readonly NotificationBridge notifications;
    bool exitRequested;
    string home;

    internal BrowserForm()
    {
        Text = "Asana WebApp";
        Size = new Size(1150, 820); MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        content.Dock = DockStyle.Fill;
        strip.Dock = DockStyle.Fill; strip.WrapContents = false; strip.AutoScroll = true;
        strip.BackColor = Color.FromArgb(242, 243, 245);
        plus.Text = "+"; plus.AccessibleName = "新しいタブ"; plus.Width = 42; plus.Dock = DockStyle.Right;
        plus.Enabled = false;
        plus.Click += async delegate { await OpenHome(); };
        var header = new Panel { Dock = DockStyle.Top, Height = 44 };
        var menuButton = new Button { Text = "⋯", AccessibleName = "アプリメニュー", Width = 42, Dock = DockStyle.Right };
        menuButton.Click += delegate { appMenu.Show(menuButton, new Point(menuButton.Width, menuButton.Height), ToolStripDropDownDirection.BelowLeft); };
        header.Controls.Add(strip); header.Controls.Add(plus);
        header.Controls.Add(menuButton);
        Controls.Add(content); Controls.Add(header);
        appMenu.Items.Add("Asanaを表示", null, delegate { Reveal(); });
        appMenu.Items.Add("新しいタブ", null, async delegate { Reveal(); await OpenHome(); });
        appMenu.Items.Add("通知について", null, delegate {
            MessageBox.Show(this, "Asana側でデスクトップ通知を有効にし、通知許可の確認で「はい」を選択してください。\nWindowsの通知設定・応答不可モードも表示に影響します。\n画面を閉じてもAsanaは接続を維持します。「終了」後やPCのスリープ中は通知を受信できません。", "Asana WebApp");
        });
        appMenu.Items.Add(new ToolStripSeparator());
        appMenu.Items.Add("終了", null, delegate { exitRequested = true; Reveal(); Close(); });
        tray.Icon = SystemIcons.Application; tray.Text = "Asana WebApp 0.1.0"; tray.ContextMenuStrip = appMenu; tray.Visible = true;
        notifications = new NotificationBridge(tray, delegate(BrowserTab tab) { Reveal(); if (!tab.Closed) SelectTab(tab); });
        tray.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Reveal(); };
        activation.Interval = 150;
        activation.Tick += delegate { if (Program.ShowEvent.WaitOne(0)) Reveal(); };
        activation.Start();
        Shown += async delegate
        {
            try
            {
                string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Asana-WA",
                    Program.TestMode ? "TestProfile" : "WebView2");
                var initialization = CoreWebView2Environment.CreateAsync(null, profile);
                if (await Task.WhenAny(initialization, Task.Delay(45000)) != initialization) throw new TimeoutException();
                environment = await initialization;
                if (closing) return;
                environment.BrowserProcessExited += delegate { Program.Log("browser-exited"); };
                home = Program.TestMode ? "https://tests.asana-wa.invalid/tabs.html" : "https://app.asana.com";
                await OpenHome();
                if (!closing) { plus.Enabled = true; Program.Signal(false); }
            }
            catch (Exception e) { StartupFailure(e); }
        };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (!closing && !exitRequested && e.CloseReason == CloseReason.UserClosing)
            { e.Cancel = true; HideToTray(); return; }
            if (!closing && tabs.Count > 0)
            {
                e.Cancel = true;
                if (!windowClosePending) BeginInvoke(new Action(async delegate {
                    windowClosePending = true;
                    try { foreach (var tab in tabs.ToArray()) if (!await CloseTab(tab)) break; }
                    finally { windowClosePending = false; if (!closing) exitRequested = false; }
                }));
                return;
            }
            closing = true;
            notifications.Dispose();
            foreach (BrowserTab tab in tabs.ToArray()) DisposeTab(tab);
            titles.Dispose();
            activation.Stop(); activation.Dispose(); tray.Visible = false; tray.Dispose(); appMenu.Dispose();
            Program.Log("window-closed");
        };
    }

    void Reveal()
    {
        if (closing) return;
        Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate(); if (selected != null && !selected.Closed) selected.View.Focus();
        Program.Log("window-shown");
    }

    void HideToTray()
    {
        Hide();
        // Keep the loaded page and its network connections. Never suspend the notification source.
        Program.Log("window-hidden count=" + tabs.Count);
    }

    void StartupFailure(Exception e)
    {
        if (closing || fatal) return;
        fatal = true;
        Program.Signal(true);
        Program.Log("error " + e.GetType().Name);
        MessageBox.Show(this, "WebView2を開始できません。Runtimeと保存先への書き込み権限を確認してください。\nエラー: " + e.GetType().Name,
            "Asana WebApp", MessageBoxButtons.OK, MessageBoxIcon.Error);
        closing = true; Environment.ExitCode = 1; Close();
    }

    async Task OpenHome()
    {
        if (closing || windowClosePending || environment == null) return;
        try { BrowserTab tab = await CreateTab(true); if (tab != null) tab.View.CoreWebView2.Navigate(home); }
        catch (Exception e) { StartupFailure(e); }
    }

    async Task<BrowserTab> CreateTab(bool activate)
    {
        if (closing || windowClosePending) return null;
        var tab = new BrowserTab { Id = ++nextId, View = new WebView2(), Header = new Panel(), Select = new Button() };
        tab.Header.Size = new Size(210, 34); tab.Header.Margin = new Padding(2);
        tab.Select.Text = "読み込み中…"; tab.Select.Dock = DockStyle.Fill;
        tab.Select.TextAlign = ContentAlignment.MiddleLeft; tab.Select.FlatStyle = FlatStyle.Flat;
        var close = new Button { Text = "×", Width = 30, Dock = DockStyle.Right, AccessibleName = "タブを閉じる" };
        tab.Header.Controls.Add(tab.Select); tab.Header.Controls.Add(close);
        tab.Select.Click += delegate { SelectTab(tab); };
        tab.Select.MouseDown += async delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Middle) await CloseTab(tab); };
        close.Click += async delegate { await CloseTab(tab); };
        tab.Error = new Label { Dock = DockStyle.Top, Height = 32, BackColor = Color.MistyRose, Visible = false, Text = "ページを読み込めませんでした。接続を確認してF5で再試行してください。" };
        tab.View.Controls.Add(tab.Error);
        tab.View.Dock = DockStyle.Fill; tab.View.Visible = false;
        tab.View.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (QueueShortcut(e.KeyData)) { e.Handled = true; e.SuppressKeyPress = true; }
        };
        tabs.Add(tab); content.Controls.Add(tab.View); strip.Controls.Add(tab.Header);
        if (activate || selected == null) SelectTab(tab);
        Trace("tab-added", tab);
        try {
            var initialization = tab.View.EnsureCoreWebView2Async(environment);
            if (await Task.WhenAny(initialization, Task.Delay(45000)) != initialization) throw new TimeoutException();
            await initialization;
        }
        catch { bool cancelled = closing || tab.Closed; if (!tab.Closed) DisposeTab(tab); if (cancelled) return null; throw; }
        if (closing || tab.Closed) return null;
        var core = tab.View.CoreWebView2;
        if (Program.TestMode) core.SetVirtualHostNameToFolderMapping("tests.asana-wa.invalid", Program.PayloadDirectory, CoreWebView2HostResourceAccessKind.DenyCors);
        core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e)
        {
            if (e.PermissionKind != CoreWebView2PermissionKind.Notifications) return;
            Uri origin;
            bool trusted = Uri.TryCreate(e.Uri, UriKind.Absolute, out origin) && origin.Scheme == "https" && origin.Host == "app.asana.com";
            if (Program.TestMode && origin != null && origin.Host == "tests.asana-wa.invalid")
            { e.State = CoreWebView2PermissionState.Allow; e.SavesInProfile = false; return; }
            if (!trusted) { e.State = CoreWebView2PermissionState.Deny; e.SavesInProfile = false; return; }
            var deferral = e.GetDeferral();
            BeginInvoke(new Action(delegate {
                try {
                    Reveal();
                    e.State = MessageBox.Show(this, "Asana（app.asana.com）からのデスクトップ通知を許可しますか？", "Asana WebApp", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes
                        ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                    e.SavesInProfile = e.State == CoreWebView2PermissionState.Allow;
                } finally { deferral.Complete(); }
            }));
        };
        core.NotificationReceived += delegate(object sender, CoreWebView2NotificationReceivedEventArgs e) {
            Program.Log("notification-received");
            e.Handled = true; // Avoid a duplicate WebView2 notification.
            var notification = e.Notification;
            BeginInvoke(new Action(delegate { if (!closing && !tab.Closed) notifications.Enqueue(notification, tab); }));
        };
        Program.Log("browser-pid " + core.BrowserProcessId);
        core.DocumentTitleChanged += delegate
        {
            if (tab.Closed) return;
            string title = core.DocumentTitle;
            tab.Select.Text = title.Length > 24 ? title.Substring(0, 24) + "…" : title;
            tab.Select.AccessibleName = title;
            titles.SetToolTip(tab.Select, title);
        };
        core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e)
        { if (!tab.Closed) tab.Error.Visible = !e.IsSuccess && !tab.ClosePending && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled;
          Trace(e.IsSuccess ? "navigation-ok" : "navigation-failed", tab); };
        core.NewWindowRequested += async delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            bool foreground = (ModifierKeys & Keys.Shift) != 0;
            e.Handled = true;
            var deferral = e.GetDeferral();
            try
            {
                Trace("new-window-request", tab);
                BrowserTab child = await CreateTab(foreground);
                if (child != null && !child.Closed && !closing) e.NewWindow = child.View.CoreWebView2;
            }
            catch (Exception error) { StartupFailure(error); }
            finally { try { deferral.Complete(); } catch (InvalidOperationException) { } }
        };
        core.WindowCloseRequested += delegate { if (!closing) BeginInvoke(new Action(async delegate { await CloseTab(tab); })); };
        core.ProcessFailed += delegate { if (!tab.Closed && !closing) { tab.Crashed = true; tab.Error.Text = "ページの処理が停止しました。F5で再試行するか、タブを開き直してください。"; tab.Error.Visible = true; } };
        return tab;
    }

    void SelectTab(BrowserTab tab)
    {
        if (tab.Closed || closing) return;
        selected = tab;
        foreach (var item in tabs)
        {
            item.View.Visible = item == tab;
            item.Select.BackColor = item == tab ? Color.White : Color.FromArgb(229, 231, 235);
            item.Select.FlatAppearance.BorderColor = item == tab ? Color.FromArgb(240, 106, 106) : Color.LightGray;
        }
        strip.ScrollControlIntoView(tab.Header);
        tab.View.BringToFront(); tab.View.Focus(); Trace("tab-selected", tab);
    }

    void DisposeTab(BrowserTab tab)
    {
        tab.Closed = true;
        tabs.Remove(tab); content.Controls.Remove(tab.View); strip.Controls.Remove(tab.Header);
        tab.View.Dispose(); tab.Header.Dispose();
    }

    async Task<bool> CloseTab(BrowserTab tab)
    {
        if (tab.Closed) return true;
        if (closing || tab.ClosePending) return false;
        if (tabs.Count == 1 && !exitRequested) { HideToTray(); return true; }
        tab.ClosePending = true;
        try { if (!await LeavePage(tab)) return false; }
        catch (Exception e) {
            Program.Log("close-error " + e.GetType().Name);
            if (!closing) MessageBox.Show(this, "タブを安全に閉じられませんでした。ページの応答を待って再試行してください。", "Asana WebApp");
            return false;
        }
        finally { tab.ClosePending = false; }
        if (tab.Closed || closing) return true;
        int index = tabs.IndexOf(tab); bool active = selected == tab;
        DisposeTab(tab);
        if (tabs.Count == 0) { selected = null; Trace("last-tab-closed", tab); closing = true; Close(); return true; }
        if (active) SelectTab(tabs[Math.Min(index, tabs.Count - 1)]);
        Trace("tab-closed", tab);
        return true;
    }

    async Task<bool> LeavePage(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;
        if (core == null || tab.Crashed || core.Source == "about:blank") return true;
        // Navigate normally to trigger the page's own beforeunload; Dispose alone bypasses it.
        // No script injection, DevTools connection, DOM access or content rewrite.
        var completion = new TaskCompletionSource<bool>();
        ulong navigation = 0;
        bool dialogOpen = false;
        EventHandler<CoreWebView2NavigationStartingEventArgs> start = delegate(object s, CoreWebView2NavigationStartingEventArgs e)
        { if (e.Uri == "about:blank") navigation = e.NavigationId; };
        EventHandler<CoreWebView2NavigationCompletedEventArgs> finish = delegate(object s, CoreWebView2NavigationCompletedEventArgs e)
        { if (navigation != 0 && navigation == e.NavigationId) completion.TrySetResult(e.IsSuccess && core.Source == "about:blank"); };
        EventHandler<CoreWebView2ScriptDialogOpeningEventArgs> dialog = delegate(object s, CoreWebView2ScriptDialogOpeningEventArgs e)
        {
            var defer = e.GetDeferral(); dialogOpen = true;
            BeginInvoke(new Action(delegate {
                try {
                    bool leave = e.Kind == CoreWebView2ScriptDialogKind.Beforeunload &&
                        MessageBox.Show(this, "このページは終了前の確認を求めています。未保存の内容が失われる可能性があります。\nこのタブを閉じますか？", "Asana WebApp", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                    if (leave) e.Accept(); else completion.TrySetResult(false);
                } finally { defer.Complete(); dialogOpen = false; }
            }));
        };
        core.NavigationStarting += start; core.NavigationCompleted += finish; core.ScriptDialogOpening += dialog;
        bool defaultDialogs = core.Settings.AreDefaultScriptDialogsEnabled;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        try {
            core.Navigate("about:blank");
            while (!completion.Task.IsCompleted) {
                if (await Task.WhenAny(completion.Task, Task.Delay(10000)) == completion.Task) break;
                if (!dialogOpen) { core.Stop(); return false; }
            }
            return await completion.Task;
        } finally {
            core.Settings.AreDefaultScriptDialogsEnabled = defaultDialogs;
            core.NavigationStarting -= start; core.NavigationCompleted -= finish; core.ScriptDialogOpening -= dialog;
        }
    }

    bool QueueShortcut(Keys keys)
    {
        Keys key = keys & Keys.KeyCode;
        bool ctrl = (keys & Keys.Control) != 0, shift = (keys & Keys.Shift) != 0;
        Action action = null;
        if (keys == (Keys.Control | Keys.T) || keys == (Keys.Control | Keys.N)) action = async delegate { await OpenHome(); };
        else if (keys == (Keys.Control | Keys.W)) action = async delegate { if (selected != null) await CloseTab(selected); };
        else if (ctrl && key == Keys.Tab) action = delegate
        {
            if (tabs.Count > 0) SelectTab(tabs[(tabs.IndexOf(selected) + (shift ? tabs.Count - 1 : 1)) % tabs.Count]);
        };
        else if (ctrl && !shift && key >= Keys.D1 && key <= Keys.D9) action = delegate
        {
            int index = key == Keys.D9 ? tabs.Count - 1 : (int)key - (int)Keys.D1;
            if (index >= 0 && index < tabs.Count) SelectTab(tabs[index]);
        };
        else if (keys == Keys.F5 || keys == (Keys.Control | Keys.R)) action = delegate { if (selected != null && selected.View.CoreWebView2 != null) selected.View.Reload(); };
        else if (keys == (Keys.Alt | Keys.Left)) action = delegate { if (selected != null && selected.View.CanGoBack) selected.View.GoBack(); };
        else if (keys == (Keys.Alt | Keys.Right)) action = delegate { if (selected != null && selected.View.CanGoForward) selected.View.GoForward(); };
        else if (keys == (Keys.Alt | Keys.F4)) action = delegate { Close(); };
        if (action == null) return false;
        BeginInvoke(new Action(delegate { if (!closing) action(); })); return true;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    { return QueueShortcut(keyData) || base.ProcessCmdKey(ref msg, keyData); }

    protected override void OnShown(EventArgs e)
    { base.OnShown(e); ShowWindow(Handle, 5); }

    void Trace(string action, BrowserTab tab)
    { Program.Log(action + " tab=" + tab.Id + " count=" + tabs.Count + " selected=" + (selected == null ? 0 : selected.Id)); }
}
