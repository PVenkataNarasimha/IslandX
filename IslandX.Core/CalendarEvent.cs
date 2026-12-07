namespace IslandX.Core;

public sealed record CalendarEvent(string Subject, DateTimeOffset Start, TimeSpan Duration, bool AllDay, string Location, string Details = "", string Calendar = "")
{
    public DateTimeOffset End => Start + Duration;

    /// <summary>Identifies an occurrence (for reminders already shown).</summary>
    public string Key => $"{Subject}|{Start:O}";

    /// <summary>True when any part of the event falls on <paramref name="day"/> (local time; the end is exclusive).</summary>
    public bool IsOn(DateOnly day)
    {
        var first = DateOnly.FromDateTime(Start.LocalDateTime);
        var last = Duration > TimeSpan.Zero ? DateOnly.FromDateTime((End - TimeSpan.FromTicks(1)).LocalDateTime) : first;
        return day >= first && day <= last;
    }

    /// <summary>"09:00 - 10:30", "All day", or "Mon 7 Dec 23:00 - Tue 8 Dec 01:00" across days.</summary>
    public string Range()
    {
        if (AllDay)
        {
            return Duration > TimeSpan.FromDays(1) ? $"All day, {Start.LocalDateTime:ddd d MMM} - {(End - TimeSpan.FromTicks(1)).LocalDateTime:ddd d MMM}" : "All day";
        }
        var (s, e) = (Start.LocalDateTime, End.LocalDateTime);
        return s.Date == e.Date || e == s.Date.AddDays(1) ? $"{s:t} - {e:t}" : $"{s:ddd d MMM t} - {e:ddd d MMM t}";
    }

    /// <summary>"All day", "Now", "In 25 min", or the start time ("15:00").</summary>
    public string When(DateTimeOffset now)
    {
        if (AllDay)
        {
            return "All day";
        }
        if (now >= Start && now < End)
        {
            return "Now";
        }
        var until = Start - now;
        if (until > TimeSpan.Zero && until < TimeSpan.FromHours(1))
        {
            return $"In {Math.Max(1, (int)Math.Ceiling(until.TotalMinutes))} min";
        }
        return Start.ToLocalTime().ToString("t");
    }
}
