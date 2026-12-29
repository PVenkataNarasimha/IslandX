using System.Runtime.InteropServices;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace IslandX.Services;

public sealed record IncomingNotification(string App, string Title, string Body, byte[]? Icon);

/// <summary>
/// Other apps' notifications as Windows shows them (UserNotificationListener).
/// Needs package identity (the installed MSIX) and the user's permission
/// (Settings > Privacy and security > Notifications). Nothing is stored:
/// each notification is passed on once. <see cref="Arrived"/> comes from a
/// Windows thread: post it to the UI thread.
/// </summary>
public sealed class NotificationWatcher : IDisposable
{
    readonly UserNotificationListener _listener;
    readonly Dictionary<string, byte[]?> _icons = new(StringComparer.OrdinalIgnoreCase);

    public event Action<IncomingNotification>? Arrived;

    NotificationWatcher(UserNotificationListener listener) => _listener = listener;

    /// <summary>Asks for access (call on the UI thread) and starts listening; or returns why it can't.</summary>
    public static async Task<(NotificationWatcher? Watcher, string? Error)> StartAsync()
    {
        if (!AppPackage.IsPackaged)
        {
            return (null, "Windows gives notifications only to installed apps. Install IslandX with its installer to use this.");
        }
        try
        {
            var listener = UserNotificationListener.Current;
            if (await listener.RequestAccessAsync() != UserNotificationListenerAccessStatus.Allowed)
            {
                return (null, "Windows didn't allow IslandX to read notifications. Allow it in Settings > Privacy and security > Notifications.");
            }
            var watcher = new NotificationWatcher(listener);
            listener.NotificationChanged += watcher.OnChanged;
            return (watcher, null);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            return (null, $"Windows refused notification access: {e.Message}");
        }
    }

    async void OnChanged(UserNotificationListener sender, UserNotificationChangedEventArgs e)
    {
        if (e.ChangeKind != UserNotificationChangedKind.Added)
        {
            return;
        }
        try
        {
            var n = sender.GetNotification(e.UserNotificationId);
            var texts = n?.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()
                .Select(t => t.Text?.Trim() ?? "").Where(t => t.Length > 0).ToList();
            if (n is null || texts is null || texts.Count == 0)
            {
                return; // Silent or custom notifications with no text.
            }
            string app;
            try
            {
                app = n.AppInfo?.DisplayInfo?.DisplayName ?? "";
            }
            catch (Exception) // For an app Windows doesn't know, even "not implemented".
            {
                app = ""; // Some apps' info can't be read; show the text anyway.
            }
            Arrived?.Invoke(new IncomingNotification(app, texts[0], string.Join(" ", texts.Skip(1)), await IconAsync(n, app)));
        }
        catch (Exception) // WinRT failures surface as many exception types, and on this thread any of them would end IslandX.
        {
            // Gone already, or access withdrawn in Settings.
        }
    }

    /// <summary>The app's logo as PNG bytes, read once per app; null when Windows has none.</summary>
    async Task<byte[]?> IconAsync(UserNotification n, string app)
    {
        lock (_icons)
        {
            if (_icons.TryGetValue(app, out var cached))
            {
                return cached;
            }
        }
        byte[]? bytes = null;
        try
        {
            if (n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(32, 32)) is { } logo) // Null for an app without one.
            {
                using var stream = await logo.OpenReadAsync();
                using var copy = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(copy);
                bytes = copy.Length is > 0 and < 512 * 1024 ? copy.ToArray() : null;
            }
        }
        catch (Exception) // The text is worth showing whatever is wrong with the picture.
        {
            // No logo for this app: the island shows a bell.
        }
        lock (_icons)
        {
            _icons[app] = bytes;
        }
        return bytes;
    }

    public void Dispose() => _listener.NotificationChanged -= OnChanged;

    /// <summary>
    /// Shows a real Windows notification from IslandX, so the whole path (Windows
    /// banner, listener, island) can be checked. Installed version only. Returns
    /// why it couldn't, or null.
    /// </summary>
    public static string? ShowTest()
    {
        if (!AppPackage.IsPackaged)
        {
            return "Needs the installed version of IslandX.";
        }
        try
        {
            var xml = new XmlDocument();
            xml.LoadXml("<toast><visual><binding template=\"ToastGeneric\"><text>IslandX test</text><text>If you see this on the island, notifications work.</text></binding></visual></toast>");
            ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(xml));
            return null;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            return $"Windows refused to show it: {e.Message}";
        }
    }

    /// <summary>
    /// False while Windows itself holds notifications back: a full-screen app
    /// or game, presentation mode, or the screen locked. Windows' Do Not
    /// Disturb / Focus is not reported by any public API.
    /// </summary>
    public static bool WindowsAcceptsNotifications() =>
        SHQueryUserNotificationState(out int state) != 0 || state == 5; // QUNS_ACCEPTS_NOTIFICATIONS

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);
}
