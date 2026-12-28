using IslandX.Core;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>
/// Other apps' notifications, as they send them to the desktop: a copy of those messages only, over a D-Bus
/// connection of its own. Nothing is taken away from the desktop, and nothing is written down.
/// </summary>
sealed class NotificationListener : IDisposable
{
    const string Common = "org.freedesktop.Notifications", Gtk = "org.gtk.Notifications";

    readonly DBusConnection _bus;
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    (string App, string Title, string Body, DateTime At) _last;

    /// <param name="PopsUp">False for one the app calls unimportant: the desktop only lists it.</param>
    public sealed record Arrival(NotificationRecord Record, bool PopsUp);

    /// <summary>On the thread that made this.</summary>
    public event Action<Arrival>? Arrived;

    NotificationListener(DBusConnection bus) => _bus = bus;

    /// <summary>The listener, or why there is none.</summary>
    public static async Task<(NotificationListener? Listener, string? Error)> StartAsync()
    {
        var bus = new DBusConnection(DBusAddress.Session ?? "");
        var listener = new NotificationListener(bus);
        try
        {
            await bus.ConnectAsync();
            await bus.BecomeMonitorAsync(listener.OnMessage,
            [
                new MatchRule { Type = MessageType.MethodCall, Interface = Common, Member = "Notify" },
                new MatchRule { Type = MessageType.MethodCall, Interface = Gtk, Member = "AddNotification" },
            ]);
            return (listener, null);
        }
        catch (Exception e) when (Bus.IsRefusal(e) || e is ArgumentException)
        {
            bus.Dispose();
            return (null, $"The desktop didn't let IslandX see notifications: {e.Message}");
        }
    }

    void OnMessage(Exception? closed, DisposableMessage message)
    {
        if (closed is not null)
        {
            return;
        }
        using (message)
        {
            try
            {
                if (Read(message.Message) is { } n)
                {
                    _ui.Post(_ => Report(n), null);
                }
            }
            catch (Exception e)
            {
                // Apps can send anything.
                Console.Error.WriteLine($"IslandX: a notification that can't be read ({e.GetType().Name})."); // Never its text.
            }
        }
    }

    static Arrival? Read(Message m)
    {
        var r = m.GetBodyReader();
        if (m.MemberAsString == "Notify" && m.SignatureAsString == "susssasa{sv}i")
        {
            string app = r.ReadString();
            r.ReadUInt32(); // The one it replaces.
            r.ReadString(); // Icon.
            string title = r.ReadString(), body = r.ReadString();
            r.ReadArrayOfString(); // Buttons.
            var hints = r.ReadDictionaryOfStringToVariantValue();
            if (hints.ContainsKey("x-canonical-private-synchronous"))
            {
                return null; // A volume or brightness bar, not a message.
            }
            string id = hints.TryGetValue("desktop-entry", out var entry) && entry.Type == VariantValueType.String ? entry.GetString() : "";
            bool low = hints.TryGetValue("urgency", out var urgency) && urgency.Type == VariantValueType.Byte && urgency.GetByte() == 0;
            return Make(DesktopApps.NameOf(id) ?? app, title, body, popsUp: !low);
        }
        if (m.MemberAsString == "AddNotification" && m.SignatureAsString == "ssa{sv}")
        {
            string id = r.ReadString();
            r.ReadString();
            var n = r.ReadDictionaryOfStringToVariantValue();
            string Text(string key) => n.TryGetValue(key, out var v) && v.Type == VariantValueType.String ? v.GetString() : "";
            return Make(DesktopApps.NameOf(id) ?? id, Text("title"), Text("body"), popsUp: Text("priority") != "low");
        }
        return null;
    }

    static Arrival Make(string app, string title, string body, bool popsUp) => new(new(app, NotificationText.Plain(title), NotificationText.Plain(body), DateTimeOffset.Now), popsUp);

    void Report(Arrival arrival)
    {
        var n = arrival.Record;
        // GNOME hands each one on to its shell in the same way, so it comes by twice.
        bool again = (n.App, n.Title, n.Body) == (_last.App, _last.Title, _last.Body) && DateTime.UtcNow - _last.At < TimeSpan.FromSeconds(1);
        _last = (n.App, n.Title, n.Body, DateTime.UtcNow);
        if (!again)
        {
            Arrived?.Invoke(arrival);
        }
    }

    public void Dispose()
    {
        Arrived = null;
        _bus.Dispose();
    }
}

/// <summary>Installed apps, by the name of their .desktop file.</summary>
static class DesktopApps
{
    /// <summary>Where .desktop files are, the user's own first.</summary>
    public static IEnumerable<string> Folders()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string shared = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dirs ? dirs : "/usr/local/share:/usr/share:/var/lib/snapd/desktop:/var/lib/flatpak/exports/share";
        return shared.Split(':', StringSplitOptions.RemoveEmptyEntries).Prepend(home).Select(f => Path.Combine(f, "applications")).Distinct();
    }

    /// <summary>"org.gnome.Nautilus" is "Files". Null when there is no such app.</summary>
    public static string? NameOf(string id)
    {
        id = id.EndsWith(".desktop", StringComparison.Ordinal) ? id[..^".desktop".Length] : id;
        if (id.Length == 0 || id.Contains('/'))
        {
            return null;
        }
        foreach (string folder in Folders())
        {
            string file = Path.Combine(folder, id + ".desktop");
            try
            {
                if (File.Exists(file) && File.ReadLines(file).FirstOrDefault(l => l.StartsWith("Name=", StringComparison.Ordinal)) is { } line)
                {
                    return line["Name=".Length..].Trim();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The next folder.
            }
        }
        return null;
    }
}
