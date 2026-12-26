using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

// Windows uses COM for clicks in Notification Center, including after the banner times out.
[ComVisible(true), Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface INotificationActivationCallback
{
    void Activate([MarshalAs(UnmanagedType.LPWStr)] string appId,
        [MarshalAs(UnmanagedType.LPWStr)] string arguments, IntPtr input, uint count);
}

[ComVisible(true), Guid("F6069A13-F4D3-4668-A3ED-A4D412798ED9"), ClassInterface(ClassInterfaceType.None)]
public sealed class ToastActivator : INotificationActivationCallback
{
    public void Activate(string appId, string arguments, IntPtr input, uint count)
    { WindowsToasts.Activate(appId, arguments); }
}

[ComVisible(true), Guid("FD1DE5FE-EEB7-485D-8800-851103EB56E6"), ClassInterface(ClassInterfaceType.None)]
public sealed class TestToastActivator : INotificationActivationCallback
{
    public void Activate(string appId, string arguments, IntPtr input, uint count)
    { WindowsToasts.Activate(appId, arguments); }
}

internal sealed class WindowsToasts : IDisposable
{
    const string Group = "AsanaWA";
    const string AppIds = @"Software\Classes\AppUserModelId\";
    static volatile WindowsToasts current;
    readonly string appId = Program.TestMode ? "AsanaWA.Desktop.Test" : "AsanaWA.Desktop";
    readonly Dictionary<string, ToastNotification> active = new Dictionary<string, ToastNotification>();
    readonly Action<string> clicked, dismissed, failed;
    readonly Control dispatcher = new Control();
    ToastNotifier notifier;
#if TRANSFER_TESTS
    internal string TestPayload;
#endif
    string iconPath;
    int cookie;
    bool initialized, disposed;

    internal WindowsToasts(Action<string> clicked, Action<string> dismissed, Action<string> failed)
    {
        this.clicked = clicked;
        this.dismissed = dismissed;
        this.failed = failed;
    }

    internal bool Available
    {
        get
        {
            if (!initialized && !disposed) Initialize();
            return notifier != null && !disposed;
        }
    }

    internal string FailureReason { get; private set; }
    internal string Setting
    {
        get
        {
            if (!Available) return "Unavailable";
            try {
                var setting = ReadSetting();
                return setting.HasValue ? setting.Value.ToString() : "初回送信前";
            }
            catch (Exception e) { Failure("setting", e); return "Unavailable"; }
        }
    }

    NotificationSetting? ReadSetting()
    {
        try { return notifier.Setting; }
        catch (Exception e)
        {
            // A newly registered desktop app may not have a Windows settings
            // record until its first Show. Let Windows apply its own policy.
            if (e.HResult != unchecked((int)0x80070490)) throw;
            return null;
        }
    }

    void Failure(string stage, Exception e)
    {
        // Never include exception messages, launch tokens or notification contents.
        FailureReason = stage + " " + e.GetType().Name + " 0x" + e.HResult.ToString("X8");
        Program.Log("toast-error " + FailureReason);
    }

    void Initialize()
    {
        initialized = true;
        string stage = "activator";
        try
        {
            dispatcher.CreateControl();
            Type activator = Program.TestMode ? typeof(TestToastActivator) : typeof(ToastActivator);
            // Register only this live session. Never register the onefile extraction path
            // as a LocalServer32 executable or launch the app after the user exits.
            cookie = new RegistrationServices().RegisterTypeForComClients(activator,
                RegistrationClassContext.LocalServer, RegistrationConnectionType.MultipleUse);
            stage = "icon";
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Asana-WA", Program.TestMode ? "TestNotifications" : "Notifications");
            Directory.CreateDirectory(directory);
            // Use the build-time PNG directly. Changing IconUri also avoids
            // reusing the previous single-colour image from the shell cache.
            const string iconName = "app.notification-color.png";
            Program.Extract(iconName, directory);
            iconPath = Path.Combine(directory, iconName);
            stage = "app-id";
            using (var key = Registry.CurrentUser.CreateSubKey(AppIds + appId))
            {
                key.SetValue("DisplayName", Program.TestMode ? "Asana WebApp (Test)" : "Asana WebApp");
                key.SetValue("IconUri", iconPath);
                key.SetValue("CustomActivator", activator.GUID.ToString("B").ToUpperInvariant());
            }
            stage = "notifier";
            notifier = ToastNotificationManager.CreateToastNotifier(appId);
            current = this;
        }
        catch (Exception e) { Failure(stage, e); }
    }

    static string Image(string path)
    {
        Uri uri;
        if (!Uri.TryCreate(path, UriKind.Absolute, out uri) || !uri.IsFile || uri.IsUnc ||
            !String.IsNullOrEmpty(uri.Host) || !File.Exists(path)) return "";
        return "<image placement=\"appLogoOverride\" src=\"" + SecurityElement.Escape(uri.AbsoluteUri) + "\"/>";
    }

    internal bool Show(string id, string title, string body, bool silent, bool requireInteraction,
        string imagePath, bool suppressPopup = false)
    {
        if (!Available || id == null || id.Length != 16 || active.ContainsKey(id)) return false;
        foreach (char c in id) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
        try
        {
            var setting = ReadSetting();
            if (setting.HasValue && setting.Value != NotificationSetting.Enabled)
            {
                FailureReason = setting.Value.ToString();
                Program.Log("toast-blocked " + FailureReason);
                return false;
            }
            string scenario = requireInteraction ? " scenario=\"reminder\"" : "";
            string actions = requireInteraction ?
                "<actions><action activationType=\"system\" arguments=\"dismiss\" content=\"閉じる\"/></actions>" : "";
            var xml = new XmlDocument();
            xml.LoadXml("<toast launch=\"" + id + "\"" + scenario + "><visual><binding template=\"ToastGeneric\">" +
                "<text>" + SecurityElement.Escape(title) + "</text><text>" + SecurityElement.Escape(body) +
                "</text>" + Image(imagePath) + "</binding></visual>" + actions +
                (silent ? "<audio silent=\"true\"/>" : "") + "</toast>");
            var toast = new ToastNotification(xml) {
                Tag = id, Group = Group, ExpirationTime = DateTimeOffset.Now.AddHours(72),
                SuppressPopup = suppressPopup
            };
            active.Add(id, toast);
            toast.Activated += OnActivated;
            toast.Dismissed += OnDismissed;
            toast.Failed += OnFailed;
#if TRANSFER_TESTS
            TestPayload = toast.Content.GetXml();
#endif
            notifier.Show(toast);
            FailureReason = null;
            return true;
        }
        catch (Exception e)
        {
            Failure("show", e);
            Remove(id);
            return false;
        }
    }

    internal static void Activate(string appId, string id)
    {
        var instance = current;
        if (instance != null && appId == instance.appId) instance.Post(id, instance.clicked);
    }

    void OnActivated(ToastNotification toast, object args) { Post(toast.Tag, clicked); }
    void OnFailed(ToastNotification toast, ToastFailedEventArgs args)
    {
        Exception error = args.ErrorCode;
        Post(toast.Tag, delegate(string id) {
            if (error != null) Failure("delivery", error);
            failed(id);
        });
    }
    void OnDismissed(ToastNotification toast, ToastDismissedEventArgs args)
    {
        // A banner timing out leaves the toast selectable in Notification Center.
        if (args.Reason != ToastDismissalReason.TimedOut) Post(toast.Tag, dismissed);
    }

    void Post(string id, Action<string> callback)
    {
        if (id == null || id.Length != 16) return;
        try
        {
            dispatcher.BeginInvoke((Action)delegate {
                // COM and WinRT may both deliver one click. Only a live local token is valid.
                if (disposed || !active.ContainsKey(id)) return;
                Remove(id);
                callback(id);
            });
        }
        catch (InvalidOperationException) { } // UI thread already shutting down.
    }

    internal void Remove(string id)
    {
        ToastNotification toast;
        if (!active.TryGetValue(id, out toast)) return;
        active.Remove(id);
        try
        {
            toast.Activated -= OnActivated;
            toast.Dismissed -= OnDismissed;
            toast.Failed -= OnFailed;
            ToastNotificationManager.History.Remove(id, Group, appId);
        }
        catch (Exception e) { Program.Log("toast-remove-error " + e.GetType().Name); }
    }

    void RemoveTestIdentity()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(AppIds + appId))
            {
                if (key != null && ((string)key.GetValue("IconUri") != iconPath ||
                    (string)key.GetValue("CustomActivator") != typeof(TestToastActivator).GUID.ToString("B").ToUpperInvariant()))
                    return;
            }
            Registry.CurrentUser.DeleteSubKey(AppIds + appId, false);
            File.Delete(iconPath);
            Directory.Delete(Path.GetDirectoryName(iconPath), false);
        }
        catch (Exception e) { Program.Log("toast-test-cleanup-error " + e.GetType().Name); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (current == this) current = null;
        foreach (string id in new List<string>(active.Keys)) Remove(id);
        if (cookie != 0)
        {
            try { new RegistrationServices().UnregisterTypeForComClients(cookie); }
            catch (COMException) { }
        }
        if (Program.TestMode && iconPath != null) RemoveTestIdentity();
        dispatcher.Dispose();
    }
}
