using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Use the Windows notification-area API already used by Potion.
// Notification text lives only in memory; no independent history/database is kept.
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
    readonly NotifyIcon tray;
    readonly Action<BrowserTab> reveal;
    readonly Queue<Item> pending = new Queue<Item>();
    readonly Timer timer = new Timer();
    Item current;

    internal NotificationBridge(NotifyIcon icon, Action<BrowserTab> show)
    {
        tray = icon; reveal = show;
        tray.BalloonTipShown += Shown;
        tray.BalloonTipClicked += Clicked;
        tray.BalloonTipClosed += Closed;
        timer.Interval = 500;
        timer.Tick += delegate {
            // Windows may suppress notifications. Never claim they were shown without its callback.
            if (current != null && !current.Shown && (DateTime.UtcNow - current.Started).TotalSeconds > 30) Finish();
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
            tray.ShowBalloonTip(8000, Shorten(title, 63), Shorten(String.IsNullOrWhiteSpace(body) ? "新しい通知があります。" : body, 255), ToolTipIcon.Info);
            Program.Log("notification-submitted");
            return;
        }
    }

    static string Shorten(string value, int length)
    { return value.Length > length ? value.Substring(0, length - 1) + "…" : value; }
    static void Report(Action action)
    { try { action(); } catch (InvalidOperationException) { } catch (System.Runtime.InteropServices.COMException) { } }

    void Shown(object sender, EventArgs e)
    {
        if (current == null || current.Cancelled) return;
        current.Shown = true;
        Report(current.Notification.ReportShown);
        Program.Log("notification-shown");
    }

    void Clicked(object sender, EventArgs e)
    {
        if (current == null || current.Cancelled) return;
        reveal(current.Tab);
        if (current.Shown) Report(current.Notification.ReportClicked);
        Finish();
    }

    void Closed(object sender, EventArgs e) { Finish(); }

    void Finish()
    {
        if (current == null) return;
        if (current.Shown && !current.Cancelled) Report(current.Notification.ReportClosed);
        Report(delegate { current.Notification.CloseRequested -= current.CloseHandler; });
        current = null;
    }

    public void Dispose()
    {
        timer.Dispose();
        tray.BalloonTipShown -= Shown; tray.BalloonTipClicked -= Clicked; tray.BalloonTipClosed -= Closed;
        Finish();
        while (pending.Count > 0) { var item = pending.Dequeue(); Report(delegate { item.Notification.CloseRequested -= item.CloseHandler; }); }
    }
}
