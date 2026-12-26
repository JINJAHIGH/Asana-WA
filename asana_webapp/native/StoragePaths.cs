using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// The build chooses the roots. The signed-in Windows account is resolved at run time.
internal sealed class StoragePaths
{
    internal readonly string Settings, Personal, Shared;
    internal bool Unavailable { get; private set; }
    internal string Warning { get; private set; }

    sealed class Config
    {
        public string userDataRoot { get; set; }
        public string sharedTemplates { get; set; }
    }

    internal static StoragePaths Open()
    {
        var tool = Environment.GetEnvironmentVariable("ASANA_WA_APP_DIR") ?? AppDomain.CurrentDomain.BaseDirectory;
        if (Program.TestMode)
            return new StoragePaths(Path.Combine(Program.PayloadDirectory, "TestSettings"), "Fixture",
                Path.Combine(Program.PayloadDirectory, "templates"), null);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("build-config.json"))
        using (var reader = new StreamReader(stream)) {
            var config = new JavaScriptSerializer().Deserialize<Config>(reader.ReadToEnd());
            var shared = Path.GetFullPath(Path.Combine(tool, config.sharedTemplates));
            var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Asana-WA");
            return new StoragePaths(config.userDataRoot, Environment.UserName, shared, legacy);
        }
    }

    internal StoragePaths(string root, string account, string shared, string legacy)
    {
        if (String.IsNullOrWhiteSpace(account) || account.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            account.EndsWith(".") || account.EndsWith(" ") || !Path.IsPathRooted(root))
            throw new InvalidDataException("個人設定の保存先が不正です。");
        var user = Path.Combine(Path.GetFullPath(root), account);
        Settings = Path.Combine(user, "Settings");
        Personal = Path.Combine(user, "DashTemplate");
        Shared = shared;
        try {
            Directory.CreateDirectory(Settings);
            Directory.CreateDirectory(Personal);
            if (legacy != null) Migrate(legacy);
        } catch (IOException) { StorageError(); }
          catch (UnauthorizedAccessException) { StorageError(); }
    }

    void StorageError()
    {
        Unavailable = true;
        Warning = "個人用フォルダーにアクセスできません。保存先とアクセス権を確認して再起動してください。";
    }

    void Migrate(string legacy)
    {
        // Import only the known settings and personal Markdown. Never touch WebView2
        // storage, account data or the notification registration. Never re-import
        // a disabled or deleted item after the initial migration.
        var marker = Path.Combine(Settings, ".migrated-v1");
        if (File.Exists(marker)) return;
        foreach (var file in new[] { "settings.json", "favorites.json", "task-history.json",
                                    "notify-stories.enabled", "notify-unread.enabled" })
            Import(Path.Combine(legacy, file), Settings);
        string old = Path.Combine(legacy, "personal-templates");
        if (Directory.Exists(old) && (File.GetAttributes(old) & FileAttributes.ReparsePoint) == 0)
            foreach (var file in Directory.GetFiles(old, "*.md"))
                if (Regex.IsMatch(Path.GetFileName(file), @"\A[a-f0-9]{32}\.md\z")) Import(file, Personal);
        File.WriteAllText(marker, "1");
    }

    void Import(string source, string directory)
    {
        if (!File.Exists(source)) return;
        string dest = Path.Combine(directory, Path.GetFileName(source));
        if (File.Exists(dest) || (File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) {
            Warning = "移行先に同名のファイルがあるか、リンクのため一部の旧データを元の場所に残しました。";
            return;
        }
        // Stage on the destination volume. Publish and verify before removing the
        // old copy, including when the new root is a different drive or UNC share.
        string stage = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.Copy(source, stage);
            if (new FileInfo(source).Length > 2 * 1024 * 1024 ||
                !File.ReadAllBytes(stage).SequenceEqual(File.ReadAllBytes(source)))
                throw new IOException("旧データを照合できませんでした。");
            File.Move(stage, dest);
            File.Delete(source);
        } finally {
            if (File.Exists(stage)) File.Delete(stage);
        }
    }
}
