using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// One UI thread, environment, tray icon and message loop for every detached window.
internal sealed class AppSession : ApplicationContext
{
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    internal readonly List<BrowserForm> Windows = new List<BrowserForm>();
    internal readonly Icon Icon;
    internal readonly NotificationBridge Notifications;
    internal readonly LocalData Data;
    internal uint ClipboardSequence;
    internal bool Exiting;
    readonly NotifyIcon tray;
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly Timer activation = new Timer();
    Task<CoreWebView2Environment> initialization;
    BrowserForm recent;
    int nextTab;

    internal AppSession()
    {
        var directory = Program.TestMode ? Path.Combine(Program.PayloadDirectory, "TestSettings") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Asana-WA");
        Data = new LocalData(directory, Environment.GetEnvironmentVariable("ASANA_WA_APP_DIR") ?? AppDomain.CurrentDomain.BaseDirectory);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
        using (var source = new Icon(stream)) Icon = (Icon)source.Clone();
        tray = new NotifyIcon { Icon = Icon, Text = "Asana WebApp 0.1.0", ContextMenuStrip = menu, Visible = true };
        Notifications = new NotificationBridge(delegate(BrowserTab tab) {
            if (tab == null) Reveal();
            else if (!tab.Closed) { tab.Owner.Reveal(); tab.Owner.SelectTab(tab); }
        });
        menu.Items.Add("Asanaを表示", null, delegate { Reveal(); });
        menu.Items.Add("設定…", null, delegate { var w = Reveal(); if (w != null) w.ShowHub("settings"); });
        menu.Items.Add("すべてのウィンドウを表示", null, delegate { foreach (var window in Windows.ToArray()) window.Reveal(); });
        menu.Items.Add("新しいタブ", null, async delegate { var window = Reveal(); if (window != null) await window.OpenHome(); });
        Notifications.AddMenuItems(menu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("終了", null, async delegate { await ExitApplication(); });
        Notifications.Privacy = Data.Settings.privacy;
        ModernMenu.Apply(menu);
        tray.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Reveal(); };
        activation.Interval = 150;
        activation.Tick += delegate { if (Program.ShowEvent.WaitOne(0)) Reveal(); };
        activation.Start();
        CreateWindow(false).Show();
    }

    internal int NextTabId() { return ++nextTab; }

    internal BrowserForm DropWindow(Point screenPoint)
    {
        if (Exiting) return null;
        // Hit-test the actual topmost window, not titles, process names, or covered rectangles.
        IntPtr root = GetAncestor(WindowFromPoint(screenPoint), 2); // GA_ROOT
        return Windows.FirstOrDefault(window => !window.IsDisposed && window.IsHandleCreated &&
            window.Handle == root && window.DropIndex(screenPoint) >= 0);
    }

    internal void ClearDropHints()
    {
        foreach (var window in Windows) window.ShowDropHint(-1);
    }
    internal async Task<CoreWebView2Environment> EnvironmentAsync()
    {
        if (initialization == null) {
            string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Asana-WA",
                Program.TestMode ? "TestProfile" : "WebView2");
#if TRANSFER_TESTS
            profile = Path.Combine(Program.PayloadDirectory, "profile");
#endif
            initialization = CoreWebView2Environment.CreateAsync(null, profile);
        }
        if (await Task.WhenAny(initialization, Task.Delay(45000)) != initialization) throw new TimeoutException();
        return await initialization;
    }

    internal BrowserForm CreateWindow(bool detached)
    {
        var window = new BrowserForm(this, detached);
        Windows.Add(window);
        window.Activated += delegate { recent = window; };
        window.FormClosed += delegate {
            Windows.Remove(window);
            if (recent == window) recent = Windows.LastOrDefault();
            Program.Log("windows count=" + Windows.Count);
            if (Windows.Count == 0) ExitThread();
        };
        Program.Log("windows count=" + Windows.Count);
        return window;
    }

    internal BrowserForm Reveal()
    {
        var window = recent != null && !recent.IsDisposed ? recent : Windows.LastOrDefault();
        if (window != null) window.Reveal();
        return window;
    }

    internal async Task ExitApplication()
    {
        if (Exiting) return;
        Exiting = true;
        try {
            foreach (var window in Windows.ToArray()) {
                window.Reveal();
                if (!await window.ExitWindow()) return;
            }
        } finally { Exiting = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) {
            activation.Dispose(); Notifications.Dispose();
            tray.Visible = false; tray.Dispose(); menu.Dispose(); Icon.Dispose();
        }
        base.Dispose(disposing);
    }
}
