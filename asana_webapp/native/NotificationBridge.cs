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
        internal CoreWebView2Deferral Deferral;
        internal BrowserTab Tab;

        internal void Complete()
        {
            var deferral = Deferral;
            Deferral = null;
            if (deferral != null) Report(deferral.Complete);
        }
        internal bool Shown, Cancelled;
        internal DateTime Started;
        internal EventHandler<object> CloseHandler;
    }
    readonly NotifyIcon tray;
    readonly Action<BrowserTab> reveal;
    readonly Queue<Item> pending = new Queue<Item>();
    readonly Timer timer = new Timer();
    Item current;
    internal int Received { get; private set; }
    internal int Submitted { get; private set; }

    internal void TestWindowsNotification()
    {
        if (pending.Count >= 32) return;
        pending.Enqueue(new Item());
        if (current == null) ShowNext();
    }

    internal NotificationBridge(NotifyIcon icon, Action<BrowserTab> show)
    {
        tray = icon; reveal = show;
        tray.BalloonTipShown += Shown;
        tray.BalloonTipClicked += Clicked;
        tray.BalloonTipClosed += Closed;
        timer.Interval = 500;
        timer.Tick += delegate {
            // Windows may suppress notifications. Never claim they were shown without its callback.
            if (current != null && (current.Cancelled || (current.Tab != null && current.Tab.Closed) ||
                (DateTime.UtcNow - current.Started).TotalSeconds >= 12)) Finish();
            if (current == null) ShowNext();
        };
        timer.Start();
    }

    internal void Enqueue(CoreWebView2Notification notification, BrowserTab tab, CoreWebView2Deferral deferral)
    {
        Received++;
        if (pending.Count >= 32 || tab.Closed) { deferral.Complete(); return; }
        var item = new Item { Notification = notification, Tab = tab, Deferral = deferral };
        item.CloseHandler = delegate { item.Cancelled = true; };
        notification.CloseRequested += item.CloseHandler;
        pending.Enqueue(item);
    }

    void ShowNext()
    {
        while (pending.Count > 0)
        {
            current = pending.Dequeue();
            bool test = current.Notification == null;
            if (!test && (current.Cancelled || current.Tab.Closed)) { Finish(); continue; }
            current.Started = DateTime.UtcNow;
            string title = test ? "Asana WebApp 通知試験" : current.Notification.Title;
            string body = test ? "Windows通知の試験です。" : current.Notification.Body;
            if (String.IsNullOrWhiteSpace(title)) title = "Asana WebApp";
            if (String.IsNullOrWhiteSpace(body)) body = "新しい通知があります。";
            tray.ShowBalloonTip(8000, Shorten(title, 63), Shorten(body, 255), ToolTipIcon.Info);
            if (!test) Submitted++;
            Program.Log(test ? "windows-submitted" : "web-submitted");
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
        var item = current;
        item.Shown = true;
        if (item.Notification != null) Report(item.Notification.ReportShown);
        item.Complete();
        Program.Log(item.Notification == null ? "windows-shown-event" : "web-shown-event");
    }

    void Clicked(object sender, EventArgs e)
    {
        if (current == null || current.Cancelled) return;
        if (current.Tab == null || current.Tab.Closed) { Finish(); return; }
        reveal(current.Tab);
        if (current.Shown) Report(current.Notification.ReportClicked);
        Finish();
    }

    void Closed(object sender, EventArgs e) { Finish(); }

    void Finish()
    {
        if (current == null) return;
        var item = current;
        current = null;
        item.Complete();
        if (item.Notification == null) return;
        if (item.Shown && !item.Cancelled && !item.Tab.Closed) Report(item.Notification.ReportClosed);
        Report(delegate { item.Notification.CloseRequested -= item.CloseHandler; });
    }

    public void Dispose()
    {
        timer.Dispose();
        tray.BalloonTipShown -= Shown; tray.BalloonTipClicked -= Clicked; tray.BalloonTipClosed -= Closed;
        Finish();
        while (pending.Count > 0)
        {
            current = pending.Dequeue();
            Finish();
        }
    }
}
