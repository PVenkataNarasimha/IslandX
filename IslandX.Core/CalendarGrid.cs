namespace IslandX.Core;

public enum CalendarView { Day, Week, Month }

/// <summary>Date arithmetic for the dashboard's calendar views and reminders.</summary>
public static class CalendarGrid
{
    public static DateOnly WeekStart(DateOnly day, DayOfWeek first) => day.AddDays(-(((int)day.DayOfWeek - (int)first + 7) % 7));

    /// <summary>The first day and number of days a view shows around <paramref name="anchor"/>. Month: 6 full weeks.</summary>
    public static (DateOnly From, int Days) Range(CalendarView view, DateOnly anchor, DayOfWeek first) => view switch
    {
        CalendarView.Day => (anchor, 1),
        CalendarView.Week => (WeekStart(anchor, first), 7),
        _ => (WeekStart(new DateOnly(anchor.Year, anchor.Month, 1), first), 42),
    };

    /// <summary>The anchor one step back (-1) or forward (+1): a day, a week or a month.</summary>
    public static DateOnly Step(CalendarView view, DateOnly anchor, int direction) => view switch
    {
        CalendarView.Day => anchor.AddDays(direction),
        CalendarView.Week => anchor.AddDays(7 * direction),
        _ => new DateOnly(anchor.Year, anchor.Month, 1).AddMonths(direction),
    };

    /// <summary>How long an event that has started still shows "Now" on the island.</summary>
    public static readonly TimeSpan CountdownAfterStart = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The timed event the island counts down to: from <paramref name="lead"/> before its
    /// start until <see cref="CountdownAfterStart"/> after; one not yet started wins over one under way.
    /// </summary>
    public static CalendarEvent? Countdown(IEnumerable<CalendarEvent> events, DateTimeOffset now, TimeSpan lead) =>
        events.Where(e => !e.AllDay && now >= e.Start - lead && now < e.Start + CountdownAfterStart && now < e.End)
            .OrderBy(e => e.Start <= now)
            .ThenBy(e => e.Start)
            .FirstOrDefault();

    /// <summary>
    /// The next reminder: the first timed event not yet started and not reminded,
    /// due <paramref name="lead"/> before its start (at once if that has passed).
    /// </summary>
    public static (CalendarEvent Event, DateTimeOffset At)? NextReminder(IEnumerable<CalendarEvent> events, DateTimeOffset now, TimeSpan lead, IReadOnlySet<string> shown) =>
        events.Where(e => !e.AllDay && e.Start > now && !shown.Contains(e.Key))
            .OrderBy(e => e.Start)
            .Select(e => ((CalendarEvent, DateTimeOffset)?)(e, e.Start - lead > now ? e.Start - lead : now))
            .FirstOrDefault();
}
