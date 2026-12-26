using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Lowercase property names are the JSON contract with the local settings window.
internal sealed class Options
{
    public bool vertical { get; set; }
    public bool compact { get; set; }
    public bool privacy { get; set; }
    public bool history { get; set; }
    public bool clipboard { get; set; }
    public bool autoName { get; set; }
    public Options() { history = clipboard = autoName = true; }
}

internal sealed class HistoryEntry
{
    public string title { get; set; }
    public string url { get; set; }
    public string time { get; set; }
}

internal sealed class PromptTemplate
{
    public string id { get; set; }
    public string title { get; set; }
    public string category { get; set; }
    public string body { get; set; }
    public bool shared { get; set; }
    public bool favorite { get; set; }
}

// Accessed on the app's UI thread. The shared directory is always read-only.
internal sealed class LocalData
{
    const string Timestamp = "yyyy/MM/dd HH:mm";
    const int HistoryLimit = 200;
    // Leave space for the settings, history, and JSON envelope in the hub snapshot.
    internal const int JsonLimit = 16 * 1024 * 1024;
    const int TemplateBudget = 12 * 1024 * 1024;
    readonly string sharedDir, personalDir, preferencesFile, historyFile, favoritesFile;
    readonly StoragePaths paths;
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = JsonLimit };
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    HashSet<string> favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string preferencesWarning, historyWarning, favoriteWarning, templateWarning;
    internal Options Settings { get; private set; }
    internal List<HistoryEntry> History { get; private set; }
    internal List<PromptTemplate> Templates { get; private set; }
    internal string Warning { get { return paths.Warning + preferencesWarning + historyWarning + favoriteWarning + templateWarning; } }

    internal LocalData(StoragePaths paths)
    {
        this.paths = paths;
        var dataDirectory = paths.Settings;
        Settings = new Options();
        History = new List<HistoryEntry>();
        Templates = new List<PromptTemplate>();
        preferencesFile = Path.Combine(dataDirectory, "settings.json");
        historyFile = Path.Combine(dataDirectory, "task-history.json");
        favoritesFile = Path.Combine(dataDirectory, "favorites.json");
        personalDir = paths.Personal;
        sharedDir = paths.Shared;
        if (paths.Unavailable) {
            Settings = new Options { history = false, clipboard = false, privacy = true };
            try { ReloadTemplates(); } catch (InvalidOperationException ex) { templateWarning = ex.Message; }
            return;
        }
        try {
            var saved = Read<Dictionary<string, object>>(preferencesFile);
            if (saved != null) {
                if (typeof(Options).GetProperties().Any(p => !saved.ContainsKey(p.Name) || !(saved[p.Name] is bool)))
                    throw new InvalidDataException();
                Settings = json.ConvertToType<Options>(saved);
            }
        }
        catch (Exception) {
            // Avoid exposing notifications or collecting more history after a damaged settings file.
            Settings = new Options { history = false, clipboard = false, privacy = true };
            preferencesWarning = "設定を読み込めませんでした。保護のため通知内容を非表示にしています。";
        }
        try {
            var entries = Read<List<HistoryEntry>>(historyFile);
            if (entries != null)
                History = entries.Where(ValidEntry).Take(HistoryLimit).ToList();
        } catch (Exception) {
            historyWarning = "閲覧履歴を読み込めませんでした。記録を再開するには履歴を消去してください。";
        }
        try {
            var ids = Read<List<string>>(favoritesFile);
            if (ids != null) favorites.UnionWith(ids.Where(id => !String.IsNullOrEmpty(id)));
        } catch (Exception) { favoriteWarning = "お気に入りを読み込めませんでした。"; }
        try { ReloadTemplates(); }
        catch (InvalidOperationException e) { templateWarning = e.Message; }
    }

    T Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 2048 * 1024) throw new InvalidDataException();
        var data = json.Deserialize<T>(File.ReadAllText(path, Utf8));
        if (data == null) throw new InvalidDataException();
        return data;
    }

    void RequireStorage()
    {
        if (paths.Unavailable) throw new InvalidOperationException(paths.Warning);
    }

    void Write(string path, string contents)
    {
        RequireStorage();
        string stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(stage, contents, Utf8);
            // A recently replaced file can be locked briefly by a concurrent reader.
            for (int attempt = 0; ; ++attempt) {
                try {
                    if (File.Exists(path)) File.Replace(stage, path, null);
                    else File.Move(stage, path);
                    break;
                } catch (IOException io) {
                    int code = io.HResult & 0xffff;
                    if (attempt >= 3 || (code != 32 && code != 33)) throw;
                    System.Threading.Thread.Sleep(10 << attempt);
                }
            }
        } catch (Exception ex) {
            throw new InvalidOperationException("保存できませんでした。空き容量と保存先のアクセス権を確認してください。", ex);
        } finally {
            try { File.Delete(stage); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal void Update(Options settings)
    {
        if (settings == null) throw new InvalidOperationException("設定を確認してください。");
        Write(preferencesFile, json.Serialize(settings));
        Settings = settings;
        preferencesWarning = null;
    }

    static string HistoryUrl(string url)
    {
        Uri uri;
        if (String.IsNullOrEmpty(url) || url.Length > 2048 ||
            !Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.Host != "app.asana.com" || uri.UserInfo != "" ||
            !Regex.IsMatch(uri.AbsolutePath, @"\A/[01]/[0-9]+/")) return null;
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    static bool ValidEntry(HistoryEntry entry)
    {
        DateTime time;
        return entry != null && !String.IsNullOrWhiteSpace(entry.title) && entry.title.Length <= 512 &&
            !String.IsNullOrEmpty(entry.url) && HistoryUrl(entry.url) == entry.url &&
            DateTime.TryParseExact(entry.time, Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    static string HistoryKey(string url)
    {
        // A task can appear under several projects, a thread can contain many stories.
        var task = Regex.Match(url, @"/1/([0-9]+)/(?:.*/)?task/([0-9]+)(?:/|$)");
        if (task.Success) return task.Groups[1].Value + "/task/" + task.Groups[2].Value;
        return Regex.Replace(url, @"(/inbox/[0-9]+/item/[0-9]+)/story/[0-9]+\z", "$1");
    }

    internal void Record(string title, string url)
    {
        if (!Settings.history || historyWarning != null || String.IsNullOrWhiteSpace(title)) return;
        url = HistoryUrl(url);
        if (url == null) return;
        title = title.Trim();
        if (title.Length > 512) title = title.Substring(0, Char.IsHighSurrogate(title[511]) ? 511 : 512);
        string now = DateTime.Now.ToString(Timestamp, CultureInfo.InvariantCulture);
        if (History.Count > 0 && History[0].url == url && History[0].title == title && History[0].time == now) return;
        string key = HistoryKey(url);
        var next = History.Where(h => HistoryKey(h.url) != key).Take(HistoryLimit - 1).ToList();
        next.Insert(0, new HistoryEntry { title = title, url = url, time = now });
        Write(historyFile, json.Serialize(next));
        History = next;
    }

    internal void Clear()
    {
        RequireStorage();
        try { if (File.Exists(historyFile)) File.Delete(historyFile); }
        catch (Exception) { throw new InvalidOperationException("閲覧履歴を消去できませんでした。"); }
        History.Clear();
        historyWarning = null;
    }

    static PromptTemplate Create(string id, string title, string category, string body, bool shared)
    {
        if (String.IsNullOrWhiteSpace(title) || title.Length > 100 || title.Any(Char.IsControl))
            throw new InvalidOperationException("テンプレート名を1～100文字の1行で入力してください。");
        if (String.IsNullOrWhiteSpace(category)) category = "未分類";
        if (category.Length > 40 || category.Any(Char.IsControl))
            throw new InvalidOperationException("カテゴリは40文字以内の1行で入力してください。");
        if (String.IsNullOrWhiteSpace(body) || body.Length > 12000 || body.Contains('\0'))
            throw new InvalidOperationException("本文を1～12,000文字で入力してください。");
        return new PromptTemplate { id = id, title = title.Trim(), category = category.Trim(),
            body = body, shared = shared };
    }

    static PromptTemplate ParseTemplate(string file, string markdown, bool shared)
    {
        // The two-line header is metadata. Keep Markdown headings and indentation inside the prompt.
        string name = Path.GetFileNameWithoutExtension(file);
        markdown = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        var header = Regex.Match(markdown, @"\A# ([^\n]+)\n<!-- category: ([^\n]+) -->\n\n?");
        if (!shared && !header.Success) throw new InvalidDataException();
        return Create((shared ? "shared:" : "personal:") + name,
            header.Success ? header.Groups[1].Value : name,
            header.Success ? header.Groups[2].Value : "未分類",
            header.Success ? markdown.Substring(header.Length) : markdown, shared);
    }

    void ReadFolder(List<PromptTemplate> result, string folder, bool shared, ref int budget)
    {
        bool invalid = false;
        foreach (string file in Directory.EnumerateFiles(folder, "*.md").OrderBy(s => s, StringComparer.OrdinalIgnoreCase)) {
            if (!shared && !Regex.IsMatch(Path.GetFileName(file), @"\A[a-f0-9]{32}\.md\z")) continue;
            try {
                var info = new FileInfo(file);
                if (info.Length > 65536 || (info.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
                var item = ParseTemplate(info.Name, File.ReadAllText(file, Utf8), shared);
                budget -= json.Serialize(item).Length + 1;
                if (budget < 0) { invalid = true; break; }
                result.Add(item);
            } catch (Exception) { invalid = true; }
        }
        if (invalid) throw new InvalidDataException();
    }

    internal void ReloadTemplates()
    {
        var result = new List<PromptTemplate>();
        bool invalid = false;
        int budget = TemplateBudget;
        try {
            if (Directory.Exists(sharedDir)) ReadFolder(result, sharedDir, true, ref budget);
            else {
                var app = Assembly.GetExecutingAssembly();
                foreach (var resource in app.GetManifestResourceNames().OrderBy(s => s, StringComparer.Ordinal)) {
                    if (!resource.StartsWith("templates.", StringComparison.Ordinal) || !resource.EndsWith(".md", StringComparison.Ordinal)) continue;
                    using (var stream = app.GetManifestResourceStream(resource))
                    using (var reader = new StreamReader(stream, Utf8)) {
                        var item = ParseTemplate(resource.Substring("templates.".Length), reader.ReadToEnd(), true);
                        budget -= json.Serialize(item).Length + 1;
                        if (budget < 0) throw new InvalidDataException();
                        result.Add(item);
                    }
                }
            }
        } catch (Exception) { invalid = true; }
        try { if (!paths.Unavailable && Directory.Exists(personalDir)) ReadFolder(result, personalDir, false, ref budget); }
        catch (Exception) { invalid = true; }
        foreach (var item in result) item.favorite = favorites.Contains(item.id);
        Templates = result;
        templateWarning = invalid ? "一部のテンプレートを読み込めませんでした。Markdownファイルの形式、容量、アクセス権を確認してください。" : null;
        if (invalid) throw new InvalidOperationException(templateWarning);
    }

    PromptTemplate Find(string id)
    {
        var item = Templates.FirstOrDefault(t => t.id == id);
        if (item == null) throw new InvalidOperationException("テンプレートが見つかりません。もう一度開いてください。");
        return item;
    }

    string PersonalFile(PromptTemplate item)
    {
        if (item.shared || !Regex.IsMatch(item.id, @"\Apersonal:[a-f0-9]{32}\z"))
            throw new InvalidOperationException("共用テンプレートは個人用に複製して編集してください。");
        return Path.Combine(personalDir, item.id.Substring("personal:".Length) + ".md");
    }

    internal string Save(string id, string title, string category, string body)
    {
        var original = String.IsNullOrEmpty(id) ? null : Find(id);
        bool create = original == null || original.shared;
        if (create) id = "personal:" + Guid.NewGuid().ToString("N");
        var item = Create(id, title, category, body, false);
        item.favorite = favorites.Contains(id);
        if (Templates.Where(t => t.id != id).Sum(t => json.Serialize(t).Length + 1) +
            json.Serialize(item).Length + 1 > TemplateBudget)
            throw new InvalidOperationException("テンプレートの合計容量が上限を超えています。使用していないテンプレートを整理してください。");
        Write(PersonalFile(item), "# " + item.title + "\n<!-- category: " + item.category + " -->\n\n" + item.body);
        if (create) Templates.Add(item);
        else Templates[Templates.IndexOf(original)] = item;
        return item.id;
    }

    internal void Delete(string id)
    {
        RequireStorage();
        var item = Find(id);
        string file = PersonalFile(item);
        if (item.favorite) Favorite(id);
        try { File.Delete(file); }
        catch (Exception) { throw new InvalidOperationException("テンプレートを削除できませんでした。"); }
        Templates.Remove(item);
    }

    internal void Favorite(string id)
    {
        var item = Find(id);
        var next = new HashSet<string>(favorites, StringComparer.OrdinalIgnoreCase);
        if (!next.Add(id)) next.Remove(id);
        Write(favoritesFile, json.Serialize(next.ToArray()));
        favorites = next;
        item.favorite = next.Contains(id);
        favoriteWarning = null;
    }
}
