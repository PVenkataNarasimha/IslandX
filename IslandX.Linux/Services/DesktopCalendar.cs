using IslandX.Core;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>
/// The calendars GNOME's own calendar shows (on this PC, and from Google and other accounts in Ubuntu's settings),
/// read from the service that keeps them (Evolution Data Server). IslandX never changes them.
/// </summary>
sealed class DesktopCalendar(Machine machine)
{
    readonly Bus _bus = machine.Session;
    const string Prefix = "org.gnome.evolution.dataserver", Root = "/org/gnome/evolution/dataserver";
    const string Sources = Prefix + ".Sources5", Calendars = Prefix + ".Calendar8", Calendar = Prefix + ".Calendar";
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(30); // It asks the internet for an online calendar the first time.

    /// <summary>The events in this time, the earliest first.</summary>
    /// <exception cref="InvalidOperationException">There is no calendar service; the message says so to the user.</exception>
    public async Task<List<CalendarEvent>> GetAsync(DateTimeOffset from, DateTimeOffset to)
    {
        IReadOnlyList<string> sources;
        try
        {
            sources = await SourcesAsync();
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            throw new InvalidOperationException("Ubuntu's calendar service didn't answer. It comes with the package evolution-data-server.", e);
        }
        var events = new List<CalendarEvent>();
        foreach (string id in sources)
        {
            try
            {
                var texts = await ReadAsync(id, from, to);
                events.AddRange(await Task.Run(() => texts.SelectMany(Read).ToList()));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"IslandX: a calendar wasn't read ({e.GetType().Name}: {e.Message})."); // One account offline: the others still show.
            }
        }
        return [.. events.OrderBy(e => e.Start)];

        List<CalendarEvent> Read(string text)
        {
            try
            {
                return IcsEvents.Read(text, from, to);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"IslandX: an event wasn't understood ({e.GetType().Name}: {e.Message}).");
                return [];
            }
        }
    }

    /// <summary>The calendars that are switched on.</summary>
    async Task<IReadOnlyList<string>> SourcesAsync()
    {
        var objects = await _bus.CallAsync(Sources, $"{Root}/SourceManager", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects", Bus.ReadObjects);
        var found = new List<string>();
        foreach (var parts in objects.Values)
        {
            if (parts.TryGetValue(Prefix + ".Source", out var source) && source["Data"].GetString() is var data
                && Setting(data, "Calendar", "Selected") == "true" && Setting(data, "Data Source", "Enabled") != "false")
            {
                found.Add(source["UID"].GetString());
            }
        }
        return found;
    }

    /// <summary>A value in text like an .ini file.</summary>
    static string? Setting(string data, string section, string key)
    {
        string? at = null;
        foreach (string line in data.Split('\n'))
        {
            if (line.StartsWith('['))
            {
                at = line.Trim().Trim('[', ']');
            }
            else if (at == section && line.StartsWith(key + "=", StringComparison.Ordinal))
            {
                return line[(key.Length + 1)..].Trim();
            }
        }
        return null;
    }

    /// <summary>Single events as they are; a repeating one whole, with the times that were moved.</summary>
    async Task<List<string>> ReadAsync(string id, DateTimeOffset from, DateTimeOffset to)
    {
        var (path, service) = await _bus.CallAsync(Calendars, $"{Root}/CalendarFactory", Prefix + ".CalendarFactory", "OpenCalendar",
            static r => (r.ReadString(), r.ReadString()), "s", (ref MessageWriter w) => w.WriteString(id), Patience);
        try
        {
            await _bus.CallAsync(service, path, Calendar, "Open", patience: Patience);
            return await TextsAsync(service, path, from, to);
        }
        finally
        {
            await _bus.CallAsync(service, path, Calendar, "Close");
        }
    }

    async Task<List<string>> TextsAsync(string service, string path, DateTimeOffset from, DateTimeOffset to)
    {
        string query = $"(occur-in-time-range? (make-time \"{from.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}\") (make-time \"{to.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}\"))";
        var found = await _bus.CallAsync(service, path, Calendar, "GetObjectList", static r => r.ReadArrayOfString(), "s", (ref MessageWriter w) => w.WriteString(query), Patience);

        var texts = new List<string>();
        var repeating = new HashSet<string>();
        foreach (string text in found)
        {
            if (!text.Contains("\nRRULE", StringComparison.Ordinal) && !text.Contains("\nRECURRENCE-ID", StringComparison.Ordinal) && !text.Contains("\nRDATE", StringComparison.Ordinal))
            {
                texts.Add(text);
            }
            else if (UidOf(text) is { } uid && repeating.Add(uid))
            {
                texts.Add(await _bus.CallAsync(service, path, Calendar, "GetObject", static r => r.ReadString(), "ss", (ref MessageWriter w) =>
                {
                    w.WriteString(uid);
                    w.WriteString("");
                }, Patience));
            }
        }
        return texts;
    }

    static string? UidOf(string text)
    {
        var lines = text.Replace("\r", "").Replace("\n ", "").Split('\n'); // Long lines are folded.
        return lines.FirstOrDefault(l => l.StartsWith("UID:", StringComparison.Ordinal))?["UID:".Length..];
    }
}
