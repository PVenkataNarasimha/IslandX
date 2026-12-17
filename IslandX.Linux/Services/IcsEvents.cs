using System.Text.RegularExpressions;
using Ical.Net.DataTypes;
using IslandX.Core;
using Calendar = Ical.Net.Calendar;
using IcsEvent = Ical.Net.CalendarComponents.CalendarEvent;

namespace IslandX.Linux.Services;

/// <summary>Calendar text (iCalendar) as the events in some days: a repeating meeting becomes one event for each time it takes place.</summary>
static partial class IcsEvents
{
    /// <param name="text">A whole calendar, or one VEVENT.</param>
    public static List<CalendarEvent> Read(string text, DateTimeOffset from, DateTimeOffset to)
    {
        if (!text.StartsWith("BEGIN:VCALENDAR", StringComparison.Ordinal))
        {
            text = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\n{text.Trim()}\r\nEND:VCALENDAR\r\n";
        }
        // Ubuntu writes time zones as "/freeassociation.sourceforge.net/Europe/Paris".
        text = ZonePrefix().Replace(text, "$1");
        var events = new List<CalendarEvent>();
        // Also those that began before and last into these days. A day earlier: whole days have no time zone.
        foreach (var o in Calendar.Load(text)?.GetOccurrences<IcsEvent>(new CalDateTime(from.UtcDateTime.AddDays(-1), "UTC")) ?? [])
        {
            var start = Time(o.Period.StartTime);
            if (start >= to)
            {
                break; // They come in order, without an end for some.
            }
            var e = (IcsEvent)o.Source;
            var end = o.Period.EffectiveEndTime is { } until ? Time(until) : start;
            if ((end > from || start >= from) && !string.Equals(e.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            {
                events.Add(new(e.Summary is { Length: > 0 } title ? title : "(no title)", start, end - start, !o.Period.StartTime.HasTime, e.Location ?? "", e.Description ?? ""));
            }
        }
        return events;
    }

    /// <summary>A day, or a time without a zone, is meant where the user is.</summary>
    static DateTimeOffset Time(CalDateTime t) =>
        t.HasTime && !t.IsFloating ? new DateTimeOffset(t.AsUtc, TimeSpan.Zero).ToLocalTime() : new DateTimeOffset(DateTime.SpecifyKind(t.Value, DateTimeKind.Local));

    [GeneratedRegex(@"(TZID[=:]""?)/[^/\r\n]+/(?:Tzfile/)?")]
    private static partial Regex ZonePrefix();
}
