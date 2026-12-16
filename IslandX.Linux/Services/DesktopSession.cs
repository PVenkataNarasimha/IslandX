using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>
/// What IslandX asks the desktop over the session bus: keep a notification, how long the keyboard and mouse
/// have been still, and whether the screen is locked. It connects at the first question. Use it on the UI thread.
/// </summary>
sealed class DesktopSession : IDisposable
{
    const string Notifications = "org.freedesktop.Notifications", NotificationsPath = "/org/freedesktop/Notifications";
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    readonly Dictionary<uint, Action> _clicks = [];
    readonly HashSet<string> _failed = [];
    Task<DBusConnection>? _bus;

    /// <summary>
    /// Puts a notification in the desktop's list; <paramref name="clicked"/> runs when the user clicks it there.
    /// Of low urgency, so GNOME shows no banner: that would lie right over the island, which says the same.
    /// </summary>
    public async Task NotifyAsync(string title, string text, Action clicked)
    {
        var id = await AskAsync("notifications", Notifications, bus =>
        {
            var w = bus.GetMessageWriter();
            w.WriteMethodCallHeader(Notifications, NotificationsPath, Notifications, "Notify", "susssasa{sv}i");
            w.WriteString("IslandX");
            w.WriteUInt32(0);
            w.WriteString("islandx");
            w.WriteString(title);
            w.WriteString(text.Replace("&", "&amp;").Replace("<", "&lt;")); // Desktops read the text as markup.
            w.WriteArray(new string[] { "default", "Open" });
            w.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = "islandx", ["urgency"] = (byte)0 });
            w.WriteInt32(-1);
            return w.CreateMessage();
        }, static r => r.ReadUInt32());
        if (id is { } shown)
        {
            _clicks[shown] = clicked;
        }
    }

    /// <summary>Time since the last key or mouse move; null when this desktop doesn't tell (GNOME does).</summary>
    public async Task<TimeSpan?> IdleAsync() =>
        await AskAsync("idle time", "org.gnome.Mutter.IdleMonitor", bus =>
            Call(bus, "org.gnome.Mutter.IdleMonitor", "/org/gnome/Mutter/IdleMonitor/Core", "org.gnome.Mutter.IdleMonitor", "GetIdletime"),
            static r => r.ReadUInt64()) is { } ms ? TimeSpan.FromMilliseconds(ms) : null;

    public async Task<bool> IsLockedAsync() =>
        await AskAsync("screen lock", "org.gnome.ScreenSaver", bus =>
            Call(bus, "org.gnome.ScreenSaver", "/org/gnome/ScreenSaver", "org.gnome.ScreenSaver", "GetActive"), static r => r.ReadBool()) ?? false;

    static MessageBuffer Call(DBusConnection bus, string service, string path, string from, string member)
    {
        var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(service, path, from, member);
        return w.CreateMessage();
    }

    delegate T Answer<T>(Reader reader);

    /// <summary>Null when the desktop has no answer; said once in the log, not at every question.</summary>
    async Task<T?> AskAsync<T>(string what, string service, Func<DBusConnection, MessageBuffer> question, Answer<T> read) where T : struct
    {
        try
        {
            var bus = await (_bus ??= ConnectAsync());
            return await bus.CallMethodAsync(question(bus), static (Message m, object? read) => ((Answer<T>)read!)(m.GetBodyReader()), read).WaitAsync(Patience);
        }
        catch (Exception e)
        {
            if (_bus is { IsFaulted: true })
            {
                _bus = null; // Try to connect again next time.
            }
            if (_failed.Add(service))
            {
                Console.Error.WriteLine($"IslandX: no {what} from this desktop ({e.Message}).");
            }
            return null;
        }
    }

    async Task<DBusConnection> ConnectAsync()
    {
        var bus = new DBusConnection(DBusAddress.Session ?? throw new InvalidOperationException("no session bus"));
        var ui = SynchronizationContext.Current;
        await bus.ConnectAsync();
        await bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Interface = Notifications, Member = "ActionInvoked", Path = NotificationsPath },
            static (Message m, object? _) => m.GetBodyReader().ReadUInt32(), (Notification<uint> n) =>
            {
                if (!n.IsCompletion && _clicks.Remove(n.Value, out var clicked))
                {
                    clicked();
                }
            }, ui!, ObserverFlags.None, null);
        await bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Interface = Notifications, Member = "NotificationClosed", Path = NotificationsPath },
            static (Message m, object? _) => m.GetBodyReader().ReadUInt32(), (Notification<uint> n) =>
            {
                if (!n.IsCompletion)
                {
                    _clicks.Remove(n.Value);
                }
            }, ui!, ObserverFlags.None, null);
        return bus;
    }

    public void Dispose()
    {
        if (_bus is { IsCompletedSuccessfully: true } bus)
        {
            bus.Result.Dispose();
        }
    }
}
