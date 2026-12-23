using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

using System.Drawing;

internal sealed class NotificationPopup : Form
{
    protected override bool ShowWithoutActivation { get { return true; } }

    internal NotificationPopup(string title, string body, Action open)
    {
        Text = "Asana WebApp 通知";
        FormBorderStyle = FormBorderStyle.None;
        // Expose the popup to the window picker during automated visual checks.
        ShowInTaskbar = Program.TestMode && Environment.GetEnvironmentVariable("ASANA_WA_TEST_NOTIFICATIONS") == "1";
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(35, 36, 42);
        ForeColor = Color.White;
        Font = SystemFonts.MessageBoxFont;
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        int unit = Font.Height;
        int width = Math.Min(23 * unit, area.Width - 24);
        ClientSize = new Size(width, 8 * unit);
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Bottom - Height - 12);
        var close = new Button { Text = "×", AccessibleName = "通知を閉じる",
            FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(width - 2 * unit, 0, 2 * unit, 2 * unit) };
        close.FlatAppearance.BorderSize = 0;
        close.Click += delegate { Close(); };
        Controls.Add(close);
        Controls.Add(new Panel { Dock = DockStyle.Left, Width = 4, BackColor = Color.FromArgb(255, 83, 105) });
        AddLine("Asana WebApp", unit, unit / 2, width - 4 * unit, unit + unit / 2, open);
        AddLine(title, unit, 2 * unit, width - 2 * unit, 2 * unit, open);
        AddLine(body, unit, 4 * unit, width - 2 * unit, 3 * unit, open);
        Click += delegate { open(); };
    }

    void AddLine(string text, int x, int y, int width, int height, Action open)
    {
        var label = new Label { Text = text, UseMnemonic = false, AutoEllipsis = true,
            Bounds = new Rectangle(x, y, width, height), Cursor = Cursors.Hand };
        label.Click += delegate { open(); };
        Controls.Add(label);
    }
}

internal sealed class NotificationBridge : IDisposable
{
    sealed class Item
    {
        internal CoreWebView2Notification Notification;
        internal BrowserTab Tab;
        internal bool Shown, Cancelled;
        internal DateTime Started;
        internal EventHandler<object> CloseHandler;
    }
    NotificationPopup popup;
    readonly Action<BrowserTab> reveal;
    readonly Queue<Item> pending = new Queue<Item>();
    readonly Timer timer = new Timer();
    Item current;

    internal NotificationBridge(Action<BrowserTab> show)
    {
        reveal = show;
        timer.Interval = 250;
        timer.Tick += delegate {
            if (current != null && (current.Cancelled || current.Tab.Closed ||
                (DateTime.UtcNow - current.Started).TotalSeconds >= 10)) Finish();
            if (current == null) ShowNext();
        };
        timer.Start();
    }

    internal void Enqueue(CoreWebView2Notification notification, BrowserTab tab)
    {
        if (pending.Count >= 32 || tab.Closed) return;
        var item = new Item { Notification = notification, Tab = tab };
        item.CloseHandler = delegate { item.Cancelled = true; };
        notification.CloseRequested += item.CloseHandler;
        pending.Enqueue(item);
    }

    void ShowNext()
    {
        while (pending.Count > 0)
        {
            current = pending.Dequeue();
            if (current.Cancelled || current.Tab.Closed) { Finish(); continue; }
            current.Started = DateTime.UtcNow;
            string title = current.Notification.Title ?? "Asana WebApp";
            string body = current.Notification.Body ?? "";
            popup = new NotificationPopup(title, String.IsNullOrWhiteSpace(body) ? "新しい通知があります。" : body, Clicked);
            popup.FormClosed += delegate { Finish(); };
            popup.Show();
            current.Shown = true;
            Report(current.Notification.ReportShown);
            Program.Log("popup-visible " + popup.Visible + " " + popup.Bounds);
            return;
        }
    }

    static void Report(Action action)
    { try { action(); } catch (InvalidOperationException) { } catch (System.Runtime.InteropServices.COMException) { } }

    void Clicked()
    {
        if (current == null || current.Cancelled || current.Tab.Closed) return;
        reveal(current.Tab);
        Report(current.Notification.ReportClicked);
        Program.Log("popup-clicked");
        Finish();
    }

    void Finish()
    {
        if (current == null) return;
        var item = current;
        current = null;
        if (popup != null) { popup.Dispose(); popup = null; }
        if (item.Shown && !item.Cancelled && !item.Tab.Closed) Report(item.Notification.ReportClosed);
        Report(delegate { item.Notification.CloseRequested -= item.CloseHandler; });
        Program.Log("popup-finished");
    }

    public void Dispose()
    {
        timer.Dispose();
        Finish();
        while (pending.Count > 0) { var item = pending.Dequeue(); Report(delegate { item.Notification.CloseRequested -= item.CloseHandler; }); }
    }
}
