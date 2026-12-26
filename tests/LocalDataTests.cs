// Runs entirely in test-owned directories. No WebView, account or clipboard access.
using System;
using System.IO;
using System.Linq;
using System.Text;

internal static class LocalDataTests
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("LocalData: " + message);
    }

    static void Invalid(Action action, string message)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("LocalData: accepted " + message);
    }

    static void VerifyMigration(string root)
    {
        string legacy = Path.Combine(root, "legacy");
        string personal = Path.Combine(legacy, "personal-templates");
        string file = Guid.NewGuid().ToString("N") + ".md";
        Directory.CreateDirectory(personal);
        File.WriteAllText(Path.Combine(personal, file), "# 旧版\n<!-- category: 自分用 -->\n\n## 本文");
        File.WriteAllText(Path.Combine(personal, "unrelated.md"), "unrelated");
        File.WriteAllText(Path.Combine(legacy, "notify-stories.enabled"), "1");
        File.WriteAllText(Path.Combine(legacy, "notify-unread.enabled"), "1");
        File.WriteAllText(Path.Combine(legacy, "task-history.json"), "[]");
        File.WriteAllText(Path.Combine(legacy, "favorites.json"), "[]");
        string shared = Path.Combine(root, "別の場所");
        Directory.CreateDirectory(shared);
        File.WriteAllText(Path.Combine(shared, "example.md"), "custom");
        string name = "テスト 1";
        var paths = new StoragePaths(root, name, shared, legacy);
        Check(!paths.Unavailable && paths.Settings == Path.Combine(root, name, "Settings") &&
              paths.Personal == Path.Combine(root, name, "DashTemplate"), "per-user target");
        var data = new LocalData(paths);
        Check(data.Templates.Count == 2 && data.Templates.Any(t => t.shared && t.body == "custom") &&
              data.Templates.Any(t => !t.shared && t.body == "## 本文"), "custom shared folder and migration");
        Check(File.Exists(Path.Combine(personal, "unrelated.md")) && !File.Exists(Path.Combine(personal, file)) &&
            File.Exists(Path.Combine(paths.Personal, file)), "non-app files or migrated files");
        foreach (var f in new[]{"notify-stories.enabled","notify-unread.enabled","task-history.json","favorites.json"})
            Check(File.Exists(Path.Combine(paths.Settings,f)) && !File.Exists(Path.Combine(legacy,f)), "option migration");
        data.Update(new Options { privacy = true });
        File.WriteAllText(Path.Combine(legacy, "settings.json"), "{}");
        var again = new StoragePaths(root, name, shared, legacy);
        Check(new LocalData(again).Settings.privacy && File.Exists(Path.Combine(legacy, "settings.json")),
            "legacy data was reimported");
        var other = new LocalData(new StoragePaths(root, "別ユーザー", shared, null));
        Check(!other.Settings.privacy && other.Templates.Single().shared, "accounts not isolated");
        var blocked = new StoragePaths(Path.Combine(legacy, "settings.json"), "blocked", shared, null);
        var offline = new LocalData(blocked);
        Check(blocked.Unavailable && !offline.Settings.history && offline.Settings.privacy &&
            offline.Templates.Single().shared, "unavailable profile did not fail closed");
        Invalid(()=>offline.Update(new Options()),"fallback settings write");
    }

    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "Asana-WA-data-" + Guid.NewGuid().ToString("N"));
        string tool = Path.Combine(root, "app");
        string defaults = Path.Combine(tool, "templates");
        var paths = new StoragePaths(root, "user", defaults, null);
        string mine = paths.Settings;
        string file = Path.Combine(defaults, "01-test.md");
        try {
            VerifyMigration(root);
            Directory.CreateDirectory(tool);
            var data = new LocalData(paths);
            Check(data.Warning == "" && data.Templates.Count >= 2 &&
                data.Templates.All(t => t.shared && !t.favorite && t.body.Length > 100), "embedded fallback");
            Check(data.Settings.history && data.Settings.clipboard && data.Settings.autoName &&
                  !data.Settings.vertical && !data.Settings.compact && !data.Settings.privacy, "defaults");
            Directory.CreateDirectory(defaults);
            data.ReloadTemplates();
            Check(data.Templates.Count == 0, "explicit empty directory must remain empty");

            const string sharedText = "# 進捗\r\n<!-- category: 調査 -->\r\n\r\n## 確認\r\n- 現在のタスク";
            File.WriteAllText(file, sharedText, Encoding.UTF8);
            data.ReloadTemplates();
            var shared = data.Templates.Single();
            Check(shared.title == "進捗" && shared.category == "調査" &&
                shared.body == "## 確認\n- 現在のタスク", "shared metadata and CRLF");
            data.Favorite(shared.id);
            const string body = "## 依頼 🗂\n\n    先頭のインデント\n\n<sample> & \"項目\"";
            string id = data.Save(shared.id, "個人用", "計画", body);
            Check(shared.id != id && data.Templates.Count == 2 && File.ReadAllText(file) == sharedText, "shared copy");
            Invalid(() => data.Delete(shared.id), "shared delete");
            Invalid(() => data.Delete("personal:..\\01-test"), "untrusted delete id");
            Invalid(() => data.Save("missing", "名前", "分類", "本文"), "untrusted edit id");
            Invalid(() => data.Save("", "名前\n改行", "分類", "本文"), "multiline title");
            Invalid(() => data.Save("", "名前", "分類", new string('字', 12001)), "oversized body");
            data.Favorite(id);
            string blankCategory = data.Save("", "新規", "", "### 内容");
            Check(data.Templates.Single(t => t.id == blankCategory).category == "未分類", "create");
            data.Delete(blankCategory);
            data.Update(new Options { vertical = true, compact = true, privacy = true,
                autoName = false, clipboard = false, history = true });
            data = new LocalData(paths);
            Check(data.Settings.vertical && data.Settings.compact && data.Settings.privacy &&
                !data.Settings.clipboard && !data.Settings.autoName, "settings after restart");
            Check(data.Templates.Count == 2 && data.Templates.All(t => t.favorite) &&
                data.Templates.Single(t => !t.shared).body == body, "favorites and Unicode round trip");
            Check(data.Save(id, "編集後", "個人", body + "!") == id, "stable edit ID");
            data.ReloadTemplates();
            var edited = data.Templates.Single(t => t.id == id);
            Check(edited.favorite && edited.title == "編集後" && edited.body == body + "!", "edit");
            data.Delete(id);
            Check(!File.ReadAllText(Path.Combine(mine, "favorites.json")).Contains(id), "deleted favorite reference");
            data.Favorite(shared.id);
            data = new LocalData(paths);
            Check(!data.Templates.Single().favorite, "delete and unfavorite");
            File.WriteAllText(file, "形式を指定しないMarkdown");
            data.ReloadTemplates();
            Check(data.Templates.Single().title == "01-test" && data.Templates.Single().body == "形式を指定しないMarkdown",
                "read changed local template");
            File.WriteAllText(Path.Combine(defaults, "02-empty.md"), "");
            Invalid(data.ReloadTemplates, "empty shared template");
            Check(data.Templates.Count == 1, "bad file did not hide other prompts");

            const string url = "https://app.asana.com/1/1/project/2/task/";
            data.Record("不正", "https://app.asana.com.evil.invalid/1/1/task/3");
            data.Record("不正", "https://user@app.asana.com/1/1/task/3");
            Check(data.History.Count == 0, "untrusted URL");
            data.Record("例", url + "1");
            data.Record("更新", "https://app.asana.com/1/1/project/4/task/1");
            Check(data.History.Count == 1 && data.History[0].title == "更新", "same task in another project");
            const string inbox = "https://app.asana.com/1/1/inbox/2/item/3/story/";
            data.Record("コメント", inbox + "4");
            data.Record("返信", inbox + "5");
            Check(data.History.Count == 2 && data.History[0].url == inbox + "5", "latest story in one thread");
            data.Clear();
            for (int i = 1; i <= 202; ++i) data.Record("例 " + i, url + i);
            data.Record("再訪問", url + "100?extra=1#comment");
            data = new LocalData(paths);
            Check(data.History.Count == 200 && data.History.Last().url == url + "3" &&
                data.History.First().title == "再訪問" && data.History.First().url == url + "100" &&
                data.History[1].url == url + "202" && data.History.First().time.Length == 16, "history cap and order");
            data.Update(new Options { history = false });
            data.Record("記録停止", url + "203");
            Check(data.History.First().url == url + "100", "history opt out");
            data.Clear();
            Check(new LocalData(paths).History.Count == 0, "clear history");
            File.WriteAllText(Path.Combine(mine, "settings.json"), "{invalid");
            data = new LocalData(paths);
            Check(data.Warning.Length > 0 && data.Settings.privacy && !data.Settings.history &&
                !data.Settings.clipboard, "safe damaged settings");
            File.WriteAllText(Path.Combine(mine, "settings.json"), "{}");
            data = new LocalData(paths);
            Check(data.Settings.privacy && !data.Settings.history && !data.Settings.clipboard, "safe missing keys");
            File.WriteAllText(Path.Combine(mine, "task-history.json"), "broken");
            data = new LocalData(paths);
            data.Update(new Options());
            data.Record("未保存", url + "1");
            Check(File.ReadAllText(Path.Combine(mine, "task-history.json")) == "broken", "corrupt history not overwritten");
            data.Clear();
            data.Record("再開", url + "1");
            Check(data.History.Count == 1, "history recording after clear");
        } finally {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
