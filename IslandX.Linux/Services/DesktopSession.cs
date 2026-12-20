using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>
/// What IslandX asks the desktop: keep a notification, how long the keyboard and mouse have been still,
/// whether the screen is locked, and show a file in its folder.
/// </summary>
/// <param name="bus">The session bus.</param>
sealed class DesktopSession(Bus bus)
{
    const string Notifications = "org.freedesktop.Notifications", NotificationsPath = "/org/freedesktop/Notifications";

    readonly Dictionary<uint, Action> _clicks = [];
    readonly HashSet<string> _failed = [];
    bool _watching;

    /// <summary>
    /// Puts a notification in the desktop's list; <paramref name="clicked"/> runs when the user clicks it there.
    /// Of low urgency, so GNOME shows no banner: that would lie right over the island, which says the same.
    /// </summary>
    public async Task NotifyAsync(string title, string text, Action clicked)
    {
        var id = await AskAsync("notifications", async () =>
        {
            if (!_watching)
            {
                await bus.WatchAsync(Signal("ActionInvoked"), static r => r.ReadUInt32(), OnClicked);
                await bus.WatchAsync(Signal("NotificationClosed"), static r => r.ReadUInt32(), id => _clicks.Remove(id));
                _watching = true;
            }
            return await bus.CallAsync(Notifications, NotificationsPath, Notifications, "Notify", static r => r.ReadUInt32(), "susssasa{sv}i", (ref MessageWriter w) =>
            {
                w.WriteString("IslandX");
                w.WriteUInt32(0);
                w.WriteString("islandx");
                w.WriteString(title);
                w.WriteString(text.Replace("&", "&amp;").Replace("<", "&lt;")); // Desktops read the text as markup.
                w.WriteArray(new string[] { "default", "Open" });
                w.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = "islandx", ["urgency"] = (byte)0 });
                w.WriteInt32(-1);
            });
        });
        if (id is { } shown)
        {
            _clicks[shown] = clicked;
        }
    }

    static MatchRule Signal(string member) => new() { Type = MessageType.Signal, Interface = Notifications, Member = member, Path = NotificationsPath };

    void OnClicked(uint id)
    {
        if (_clicks.Remove(id, out var clicked))
        {
            clicked();
        }
    }

    /// <summary>Time since the last key or mouse move; null when this desktop doesn't tell (GNOME does).</summary>
    public async Task<TimeSpan?> IdleAsync() =>
        await AskAsync("idle time", () => bus.CallAsync("org.gnome.Mutter.IdleMonitor", "/org/gnome/Mutter/IdleMonitor/Core", "org.gnome.Mutter.IdleMonitor", "GetIdletime", static r => r.ReadUInt64()))
            is { } ms ? TimeSpan.FromMilliseconds(ms) : null;

    public async Task<bool> IsLockedAsync() =>
        await AskAsync("screen lock", () => bus.CallAsync("org.gnome.ScreenSaver", "/org/gnome/ScreenSaver", "org.gnome.ScreenSaver", "GetActive", static r => r.ReadBool())) ?? false;

    /// <summary>Runs <paramref name="changed"/> when the screen is locked (true) or unlocked (false).</summary>
    public async Task WatchLockAsync(Action<bool> changed) =>
        await AskAsync("screen lock changes", async () =>
        {
            await bus.WatchAsync(new MatchRule { Type = MessageType.Signal, Interface = "org.gnome.ScreenSaver", Member = "ActiveChanged", Path = "/org/gnome/ScreenSaver" },
                static r => r.ReadBool(), changed);
            return true;
        });

    /// <summary>Opens the file's folder with the file selected. It never runs the file.</summary>
    public async void ShowInFolder(string path)
    {
        try
        {
            await bus.CallAsync("org.freedesktop.FileManager1", "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1", "ShowItems", "ass", (ref MessageWriter w) =>
            {
                w.WriteArray(new string[] { new Uri(path).AbsoluteUri });
                w.WriteString("");
            });
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            Command.Open("xdg-open", Path.GetDirectoryName(path)!); // A file manager that can't select one.
        }
    }

    /// <summary>Null when the desktop has no answer; said once in the log, not at every question.</summary>
    async Task<T?> AskAsync<T>(string what, Func<Task<T>> question) where T : struct
    {
        try
        {
            return await question();
        }
        catch (Exception e)
        {
            if (_failed.Add(what))
            {
                Console.Error.WriteLine($"IslandX: no {what} from this desktop ({e.Message}).");
            }
            return null;
        }
    }
}
