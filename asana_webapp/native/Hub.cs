using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed partial class BrowserForm
{
    WebView2 hubView;
    BrowserTab hubTarget;
    string hubPage, backdrop, historyWarning;
    bool inserting;

    // Only this isolated, in-memory document has a settings bridge. No host
    // objects, history or template list are exposed to a normal Asana document.
    sealed class Request
    {
        public string action { get; set; }
        public Options settings { get; set; }
        public string id { get; set; }
        public string title { get; set; }
        public string category { get; set; }
        public string body { get; set; }
        public string url { get; set; }
    }

    async Task<string> BackgroundAsync()
    {
        var tab = selected;
        if (tab == null || !Live(tab)) return null;
        try {
            using (var buffer = new MemoryStream()) {
                await tab.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, buffer);
                if (buffer.Length == 0 || buffer.Length > 1600000) return null;
                return "data:image/jpeg;base64," + Convert.ToBase64String(buffer.ToArray());
            }
        } catch (Exception) { return null; }
    }

    internal async void ShowHub(string page, BrowserTab target = null)
    {
        if (hubView != null || closing || session.Exiting || environment == null) return;
        hubPage = page;
        hubTarget = target;
        var view = hubView = new WebView2 { Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
            AnchorStyles.Left | AnchorStyles.Right, Bounds = ClientRectangle, DefaultBackgroundColor = Color.FromArgb(235,238,244) };
        try {
            var image = await BackgroundAsync();
            if (hubView != view || closing || IsDisposed) return;
            backdrop = image;
            Controls.Add(view);
            view.BringToFront();
            await view.EnsureCoreWebView2Async(environment);
            if (hubView != view || closing || view.IsDisposed) return;
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            bool opening = true;
            core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) {
                // Permit the single NavigateToString request. Links and dropped files
                // must never replace the local document that owns the settings bridge.
                if (!opening || (e.Uri != "about:blank" && !e.Uri.StartsWith("data:text/html", StringComparison.Ordinal)))
                    e.Cancel = true;
                opening = false;
            };
            core.PermissionRequested += delegate(object s, CoreWebView2PermissionRequestedEventArgs e) {
                e.State = CoreWebView2PermissionState.Deny; e.SavesInProfile = false;
            };
            core.WebMessageReceived += HubMessage;
            core.ProcessFailed += delegate { if (hubView == view && !closing) BeginInvoke(new Action(CloseHub)); };
            core.NavigateToString(ResourceText("hub.html").Replace("__FONT_AWESOME_JSON__", FontIcons.Json));
            await Task.Delay(10000);
            if (hubView == view && !view.Visible && Visible) throw new TimeoutException();
        } catch (Exception e) {
            if (view != hubView || IsDisposed || closing) return;
            Program.Log("hub-open " + e.GetType().Name);
            CloseHub();
            MessageBox.Show(this, "設定画面を開けませんでした。もう一度お試しください。", "Asana WebApp");
        }
    }

    void HubMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var view = hubView;
        if (closing || view == null || view.IsDisposed || view.CoreWebView2 != sender ||
            e.Source != "about:blank" || view.CoreWebView2.Source != "about:blank") return;
        var raw = e.WebMessageAsJson;
        if (raw.Length > 100000) return;
        BeginInvoke(new Action(delegate {
            if (hubView != view || view.IsDisposed || closing || inserting) return;
            try {
                var request = Json.Deserialize<Request>(raw);
                if (request == null) return;
                var data = session.Data;
                string saved = null, error = null, notice = null;
                switch (request.action) {
                    case "ready":
                        try { data.ReloadTemplates(); } catch (InvalidOperationException ex) { error = ex.Message; }
                        error = error ?? historyWarning ?? data.Warning;
                        header.Enabled = content.Enabled = false;
                        if (clipboardBar != null) clipboardBar.Enabled = false;
                        view.Bounds = ClientRectangle;
                        view.Visible = true; view.BringToFront(); view.Focus();
                        break;
                    case "settings": SaveSettings(request.settings); break;
                    case "testNotification":
                        notice = session.Notifications.TestWindowsNotification()
                            ? "Windows にテスト通知を送りました。通知センターで表示を確認してください。"
                            : session.Notifications.Status();
                        break;
                    case "aboutNotifications":
                        notice = session.Notifications.Status();
                        break;
                    case "clear": data.Clear(); historyWarning = null; break;
                    case "open":
                        if (!data.History.Any(row => row.url == request.url) || !IsTaskPage(request.url)) return;
                        CloseHub();
                        OpenFromHistory(request.url);
                        return;
                    case "favorite": data.Favorite(request.id); break;
                    case "save": saved = data.Save(request.id, request.title, request.category, request.body); break;
                    case "delete": data.Delete(request.id); break;
                    case "insert": InsertPrompt(view, request.id); return;
                    case "close": CloseHub(); return;
                    default: return;
                }
                SendState(error, saved, notice);
            } catch (InvalidOperationException ex) { SendState(ex.Message, null); }
              catch (Exception) { SendState("操作に失敗しました。入力内容を確認してください。", null); }
        }));
    }

    async void OpenFromHistory(string url) { await OpenLink(url); }

    void SendState(string error, string saved, string notice = null)
    {
        if (hubView == null || closing || hubView.IsDisposed) return;
        var data = session.Data;
        try {
            hubView.CoreWebView2.PostWebMessageAsJson(Json.Serialize(new {
                type = "state", page = hubPage, canInsert = hubTarget != null,
                settings = data.Settings, history = data.History, templates = data.Templates,
                icon = Mark, backdrop = backdrop, error = error, savedId = saved, notice = notice
            }));
            backdrop = null;
        } catch (Exception e) { Program.Log("hub-state " + e.GetType().Name); CloseHub(); }
    }

    internal static string InsertScript(string body)
    {
        string origin = Program.TestMode ? "https://tests.asana-wa.invalid" : "https://app.asana.com";
        return "location.origin===" + Json.Serialize(origin) + " && window.__asanaWaPageTools?.insert(" +
            Json.Serialize(body).Replace("\u2028","\\u2028").Replace("\u2029","\\u2029") + ")";
    }

    async void InsertPrompt(WebView2 view, string id)
    {
        var target = hubTarget;
        var template = session.Data.Templates.FirstOrDefault(t => t.id == id);
        inserting = true;
        try {
            if (target != null && target == selected && target.Owner == this && Live(target) && template != null &&
                NotificationBridge.Trusted(target.View.CoreWebView2.Source)) {
                // Keep the editor focusable for the paste transaction. The popup
                // still covers the page until the result has been checked.
                content.Enabled = true;
                string result = await target.View.CoreWebView2.ExecuteScriptAsync(InsertScript(template.body));
                if (hubView != view) return;
                if (result == "true") { CloseHub(); return; }
            }
        } catch (Exception e) { Program.Log("dash-insert " + e.GetType().Name); }
        finally {
            inserting = false;
            if (hubView == view && !closing) content.Enabled = false;
        }
        if (hubView == view) SendState("Dash の入力欄を確認できませんでした。もう一度 @ の横から開いてください。", null);
    }

    void CloseHub()
    {
        var current = hubView;
        if (current == null) return;
        hubView = null; hubTarget = null; backdrop = null;
        if (!closing && !IsDisposed) {
            header.Enabled = content.Enabled = true;
            if (clipboardBar != null) clipboardBar.Enabled = true;
        }
        if (!current.IsDisposed) current.Dispose();
        if (!closing && !IsDisposed && selected != null && Live(selected)) selected.View.Focus();
    }
}
