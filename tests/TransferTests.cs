// Development-only integration harness; never compiled into the distribution.
// Real WebView2, synthetic local pages and direct component calls (no SendInput/hooks).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal static class TransferTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static List<BrowserTab> Tabs(BrowserForm form) { return (List<BrowserTab>)typeof(BrowserForm).GetField("tabs", Private).GetValue(form); }
    static void Call(BrowserForm form, string method, params object[] args) { typeof(BrowserForm).GetMethod(method, Private).Invoke(form, args); }
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    [STAThread]
    static void Main()
    {
        typeof(Program).GetMethod("SetProcessDpiAwarenessContext", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { new IntPtr(-4) });
        Program.TestMode = true;
        Program.PayloadDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        Program.TestLog = Path.Combine(Program.PayloadDirectory, "trace.log");
        File.WriteAllText(Program.TestLog, "");
        Program.ShowEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
        CoreWebView2Environment.SetLoaderDllFolderPath(Program.PayloadDirectory);
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        using (var session = new AppSession())
        using (var timer = new System.Windows.Forms.Timer { Interval = 100 }) {
            timer.Tick += async delegate {
                timer.Stop();
                try { await Verify(session); File.WriteAllText(Path.Combine(Program.PayloadDirectory, "result.txt"), "PASS: transfer, round-trip, insertion, state, negative-hit-test, empty-source, navigation"); }
                catch (Exception error) { Environment.ExitCode = 1; File.WriteAllText(Path.Combine(Program.PayloadDirectory, "result.txt"), error.ToString()); }
                await session.ExitApplication();
                foreach (var window in session.Windows.ToArray()) {
                    typeof(BrowserForm).GetField("closing", Private).SetValue(window, true); window.Close();
                }
            };
            timer.Start(); Application.Run(session);
        }
        Program.ShowEvent.Dispose();
    }

    static async Task Ready(BrowserTab tab)
    {
        for (int i = 0; i < 500; i++) {
            if (tab.View.CoreWebView2 != null && tab.View.CoreWebView2.Source.StartsWith("https://tests.asana-wa.invalid/")) {
                if (await tab.View.CoreWebView2.ExecuteScriptAsync("document.readyState === 'complete' && !!document.querySelector('input')") == "true") return;
            }
            await Task.Delay(20);
        }
        throw new TimeoutException("Synthetic page did not initialize");
    }

    static void TransferTo(BrowserTab tab, BrowserForm target, int insertBefore)
    {
        var source = tab.Owner;
        // Component-level transfer test, independent of foreground focus restrictions.
        // Physical mouse routing is verified separately; do not label this as a drag test.
        source.ShowDropHint(0); target.ShowDropHint(insertBefore);
        Call(source, "MoveTabTo", tab, target, insertBefore);
        var session = (AppSession)typeof(BrowserForm).GetField("session", Private).GetValue(target);
        Check(session.Windows.All(window => (int)typeof(BrowserForm).GetField("insertion", Private).GetValue(window) == -1), "Drop hint remained");
    }

    static async Task Verify(AppSession session)
    {
        var first = session.Windows.Single();
        Program.Log("verify-start");
        for (int i=0; Tabs(first).Count == 0 && i<500; i++) await Task.Delay(20);
        Check(Tabs(first).Count > 0, "No initial tab after initialization wait");
        await Ready(Tabs(first)[0]); Program.Log("verify-initial-ready");
        await first.OpenHome(); await first.OpenHome();
        Program.Log("verify-three count=" + Tabs(first).Count);
        var tab = Tabs(first)[1]; await Ready(tab); await Ready(Tabs(first)[2]);
        var view = tab.View; var core = view.CoreWebView2;
        int navigations = 0; core.NavigationStarting += delegate { navigations++; };
        await core.ExecuteScriptAsync("document.querySelector('input').value='round-trip-123'; window.scrollTo(0,400)");
        string scroll = await core.ExecuteScriptAsync("window.scrollY");
        Call(first, "DetachTab", tab, new Point(first.Left+300, first.Top+180));
        var second = tab.Owner;
        Check(second != first && session.Windows.Count == 2, "Detach failed");
        await second.OpenHome(); await Ready(Tabs(second).Last());
        TransferTo(tab, first, 1);
        Check(tab.Owner == first && Tabs(first)[1] == tab && Tabs(second).Count == 1, "Existing-window insertion failed");
        Check(view == tab.View && core == tab.View.CoreWebView2, "Browser recreated");
        Check(await core.ExecuteScriptAsync("document.querySelector('input').value") == "\"round-trip-123\"", "Input lost");
        Check(await core.ExecuteScriptAsync("window.scrollY") == scroll, "Scroll lost");
        TransferTo(tab, second, 0);
        Check(Tabs(second)[0] == tab && Tabs(first).Count == 2, "Reverse transfer failed");
        var other = Tabs(second)[1]; TransferTo(other, first, 0);
        TransferTo(tab, first, Tabs(first).Count);
        Check(session.Windows.Count == 1 && second.IsDisposed, "Empty source remained");
        Check(Tabs(first).Last() == tab && navigations == 0, "Order or navigation changed");
        first.Hide();
        Check(session.DropWindow(first.PointToScreen(new Point(30,50))) == null, "Hidden target accepted");
        first.Reveal();
        using (var cover = new Form { TopMost = true, StartPosition = FormStartPosition.Manual, Bounds = first.Bounds, Text = "Integration test cover" }) {
            cover.Show(); cover.BringToFront();
            Check(session.DropWindow(Tabs(first)[0].Header.PointToScreen(new Point(20,16))) == null, "Covered target accepted");
        }
    }
}
