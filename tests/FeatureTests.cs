using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.WinForms;

internal static class FeatureTests
{
    static void Check(bool condition, string label) { TransferTests.Check(condition, label); }

    static async Task WaitFor(WebView2 hub, string script, string label)
    {
        for (int attempt = 0; attempt < 80; ++attempt) {
            if (await hub.CoreWebView2.ExecuteScriptAsync("!!(" + script + ")") == "true") return;
            await Task.Delay(40);
        }
        Check(false, label);
    }

    static async Task VerifyHub(WebView2 hub, AppSession session)
    {
        Check(Program.TestMode && hub.CoreWebView2.Source == "about:blank", "Hub fixture not isolated");
        var core = hub.CoreWebView2;
        await WaitFor(hub, "document.querySelectorAll('.notification-tools button').length===2 && document.querySelector('.nav-item svg path').getAttribute('d').length>50",
            "Notification tools or Font Awesome icons missing");
        await core.ExecuteScriptAsync("document.querySelector('[data-setting=aboutNotifications]').click()");
        await WaitFor(hub, "document.querySelector('#notice').open && document.querySelector('#notice-text').textContent.includes('プライバシーモード')",
            "Notification status is not available from settings");
        await core.ExecuteScriptAsync("document.querySelector('#dismiss-notice').click()");
        bool original = session.Data.Settings.privacy;
        foreach (bool state in new[] { !original, original }) {
            await core.ExecuteScriptAsync("document.querySelector('[data-setting=privacy]').click()");
            await WaitFor(hub, "document.querySelector('[data-setting=privacy]').getAttribute('aria-checked')==='" +
                (state ? "true" : "false") + "'", "Privacy switch did not refresh");
            Check(session.Notifications.Privacy == state && session.Data.Settings.privacy == state, "Privacy state mismatch");
        }
        var originalCount = session.Data.Templates.Count;
        await core.ExecuteScriptAsync("document.querySelector('#nav button:last-child').click()");
        await WaitFor(hub, "getComputedStyle(document.querySelector('.selected .star')).opacity==='1' && [...document.querySelectorAll('.template:not(.selected):not(:hover) .star')].some(b=>getComputedStyle(b).opacity==='0') && !document.body.innerText.includes('EXE 横')",
            "Template favorite visibility or old location note");
        await core.ExecuteScriptAsync(@"document.querySelector('.toolbar .primary').click();
          document.querySelector('.editor input').value='Fixture';
          document.querySelector('.editor textarea').value='## Test\n\n- A';
          document.querySelector('.editor .primary').click()");
        await WaitFor(hub,"document.querySelector('.preview-text h2')?.textContent==='Fixture'","Template save did not return a preview");
        Check(session.Data.Templates.Count==originalCount+1, "Personal copy missing");
        var id = session.Data.Templates.Last(t => !t.shared && t.title=="Fixture").id;
        await core.ExecuteScriptAsync("document.querySelector('.selected .star').click()");
        await WaitFor(hub, "getComputedStyle(document.querySelector('.selected .star path')).fill==='rgb(255, 189, 54)'", "Favorite not highlighted");
        await core.ExecuteScriptAsync(@"document.querySelector('.actions .btn').click();
          document.querySelector('.editor input').value='Fixture edited';
          document.querySelector('.editor .primary').click()");
        await WaitFor(hub,"document.querySelector('.preview-text h2')?.textContent==='Fixture edited'","Template edit failed");
        Check(session.Data.Templates.Any(t=>t.id==id && t.favorite && t.title=="Fixture edited"),"Edit lost favorite or changed identity");
        await core.ExecuteScriptAsync("document.querySelector('.actions .danger').click();document.querySelector('#stay').click()");
        Check(session.Data.Templates.Count==originalCount+1, "Cancel deleted the template");
        await core.ExecuteScriptAsync("document.querySelector('.actions .danger').click();document.querySelector('#proceed').click()");
        await WaitFor(hub, "!document.querySelector('.selected .star') || document.querySelector('.preview-text h2').textContent!=='Fixture edited'", "Template delete did not refresh");
        Check(session.Data.Templates.Count==originalCount && session.Data.Templates.All(t=>t.id!=id), "Template delete failed");
        await core.ExecuteScriptAsync("document.querySelectorAll('#nav button')[1].click()");
        await WaitFor(hub, "document.querySelectorAll('.visit').length===2 && document.querySelector('.visit .source').textContent==='受信トレイ' && document.querySelectorAll('.source')[1].textContent==='直接リンク'", "History source badges");
        await core.ExecuteScriptAsync(@"const search=document.querySelector('.toolbar input');
            search.value='Direct';search.dispatchEvent(new Event('input'))");
        await WaitFor(hub, "document.querySelectorAll('.visit').length===1 && !document.querySelector('.visit .inbox')", "History search failed");
        await core.ExecuteScriptAsync("document.querySelector('.toolbar .danger').click();document.querySelector('#proceed').click()");
        await WaitFor(hub, "!document.querySelector('.visit')", "History clear failed");
        Check(!session.Data.History.Any(),"History remained in test profile");
        Program.Log("verify-hub-privacy-template-save-favorite-edit-cancel-delete");
    }

    internal static async Task Verify(BrowserForm form, AppSession session)
    {
        const string story = "https://app.asana.com/1/123/inbox/345/item/67/story/89";
        Check(BrowserForm.IsTaskPage(story) && BrowserForm.IsTaskPage("https://app.asana.com/1/123/project/45/task/67") &&
            BrowserForm.IsTaskPage("https://app.asana.com/0/1/2/f") && !BrowserForm.IsTaskPage("https://app.asana.com/1/123/inbox/345"),
            "History routing");
        Check(BrowserForm.AsanaLink("  " + story + "  ") == story, "Valid clipboard link rejected");
        foreach (var bad in new[]{"http://app.asana.com/0/1/2", "https://app.asana.com.evil.invalid/",
            "https://app.asana.com@evil.invalid/","https://app.asana.com:9443/",story+"\nmore","javascript:void(0)", "https://bad@ app.asana.com/"})
            Check(BrowserForm.AsanaLink(bad) == null, "Invalid clipboard URL accepted");
        string raw = "● 「テスト」の受信トレイ - 修正 - 確認 - Asana";
        Check(BrowserForm.ShortTitle(raw, null, true) == "● 修正 - 確認" && BrowserForm.ShortTitle(raw, "ABC", false)==raw, "Auto title fallback");
        var tab = TransferTests.Tabs(form).Single();
        var core = tab.View.CoreWebView2;
        string old = await core.ExecuteScriptAsync("document.title");
        await core.ExecuteScriptAsync(@"(() => {
          let node=document.createElement('div');node.id='featuresFixture';
          node.innerHTML='<div class=TaskPane><div class=TaskPaneTitle><textarea>タスク A</textarea></div></div>'+
            '<div class=CommentComposer><div contenteditable=true>skip</div><button aria-label=@メンション></button></div>'+
            '<div class=CopilotInputObjectiveCard-container><div class=CopilotInputObjectiveCard-input><div contenteditable=true>draft</div></div>'+
            '<div class=CopilotInputObjectiveCard-inputActions><button aria-label=@メンション></button></div></div>';
          document.body.prepend(node);document.title='受信トレイ - Asana';
        })()");
        for(int i=0;i<60 && tab.Header.Text!="タスク A";i++)await Task.Delay(60);
        Check(tab.Header.Text=="タスク A","Task name from open details not reflected");
        Check(await core.ExecuteScriptAsync("document.querySelectorAll('[data-awa-dash]').length===1 && !document.querySelector('.CommentComposer [data-awa-dash]')")=="true","Dash not isolated");
        Check(await core.ExecuteScriptAsync(BrowserForm.InsertScript("test"))=="false","Insertion without a target was allowed");
        await core.ExecuteScriptAsync("document.querySelector('#featuresFixture').remove(); document.title="+old);
        await Task.Delay(550);
        Check(tab.Header.Text!="タスク A", "Task name not reset");
        Check(session.Data.Templates.Count>=2,"Missing shared templates");
        var appMenu = (System.Windows.Forms.ContextMenuStrip)typeof(BrowserForm)
            .GetField("appMenu", BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
        Check(!appMenu.Items.Cast<System.Windows.Forms.ToolStripItem>().Any(i => i.Text == "Windows通知を試験" || i.Text == "通知について"),
            "Old notification commands left on the tab bar");
        var field = typeof(BrowserForm).GetField("hubView",BindingFlags.NonPublic|BindingFlags.Instance);
        Check(Program.TestMode, "Expected isolated settings");
        session.Data.Record("Direct", "https://app.asana.com/1/123/project/45/task/67");
        session.Data.Record("Inbox", story);
        form.ShowHub("settings");
        WebView2 hub = null;
        for(int i=0;i<100;i++){
            await Task.Delay(70);
            hub = (WebView2)field.GetValue(form);
            if(hub!=null && hub.Visible && hub.CoreWebView2!=null &&
                await hub.CoreWebView2.ExecuteScriptAsync("!!document.querySelector('[data-setting=privacy]')")=="true")break;
        }
        Check(hub!=null && hub.Visible && hub.CoreWebView2.Source=="about:blank","Local settings hub did not open");
        await VerifyHub(hub, session);
        await hub.CoreWebView2.ExecuteScriptAsync("document.getElementById('close').click()");
        for(int i=0;i<50 && field.GetValue(form)!=null;i++)await Task.Delay(30);
        Check(field.GetValue(form)==null, "Hub failed to close");
        Check(tab.View.Enabled, "Closing hub did not re-enable original tab");
        Program.Log("verify-links-task-name-dash-settings");
    }
}
