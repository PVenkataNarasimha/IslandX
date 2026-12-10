namespace IslandX.Core;

public enum BreakKind { Eye, Stretch }

/// <summary>
/// Break reminders from continuous use: an eye break (the 20-20-20 rule) and a stretch.
/// The caller ticks it with how long there has been no keyboard or mouse input; time
/// away starts the counts over, so a reminder only comes after real, unbroken use.
/// Pure logic: the caller passes the time, so it is testable.
/// </summary>
public sealed class BreakTracker
{
    /// <summary>Away this long and the eyes have rested: the eye-break count starts over.</summary>
    public static readonly TimeSpan EyeRest = TimeSpan.FromMinutes(1);

    /// <summary>Away this long and the body has moved: the stretch count starts over too.</summary>
    public static readonly TimeSpan StretchRest = TimeSpan.FromMinutes(5);

    DateTimeOffset? _eyeFrom, _stretchFrom;

    /// <summary>
    /// <paramref name="idle"/>: time since the last input. <paramref name="away"/>: locked, or
    /// already on a break. An interval of zero turns that reminder off. Returns the break that is due, if any.
    /// </summary>
    public BreakKind? Update(DateTimeOffset now, TimeSpan idle, bool away, TimeSpan eyeEvery, TimeSpan stretchEvery)
    {
        _eyeFrom ??= now;
        _stretchFrom ??= now;
        if (away || idle >= StretchRest)
        {
            _eyeFrom = _stretchFrom = now;
            return null;
        }
        if (idle >= EyeRest)
        {
            _eyeFrom = now;
            return null;
        }
        if (stretchEvery > TimeSpan.Zero && now - _stretchFrom >= stretchEvery)
        {
            _stretchFrom = _eyeFrom = now; // A stretch rests the eyes too.
            return BreakKind.Stretch;
        }
        if (eyeEvery > TimeSpan.Zero && now - _eyeFrom >= eyeEvery)
        {
            _eyeFrom = now;
            return BreakKind.Eye;
        }
        return null;
    }

    /// <summary>Reminders turned off: the next tick starts counting afresh.</summary>
    public void Reset() => _eyeFrom = _stretchFrom = null;
}

/// <summary>What today held for the daily summary (today.json). A new day starts at zero.</summary>
public sealed class TodayLog
{
    public DateOnly Date { get; set; }
    public int FocusRounds { get; set; }
    public int FocusMinutes { get; set; }

    /// <summary>Today's summary was shown (so a restart doesn't show it again).</summary>
    public bool SummaryShown { get; set; }

    /// <summary>Today's weekly summary was shown (Sundays).</summary>
    public bool WeekSummaryShown { get; set; }

    /// <summary>Today's morning briefing was shown.</summary>
    public bool BriefingShown { get; set; }

    /// <summary>Focus minutes of each of the last 7 days, for the weekly summary.</summary>
    public Dictionary<DateOnly, int> FocusWeek { get; set; } = [];

    /// <summary>Moves to <paramref name="today"/>, clearing an older day. The file is untrusted: counts are kept sane.</summary>
    public TodayLog For(DateOnly today)
    {
        if (Date != today)
        {
            (Date, FocusRounds, FocusMinutes, SummaryShown, WeekSummaryShown, BriefingShown) = (today, 0, 0, false, false, false);
        }
        FocusRounds = Math.Clamp(FocusRounds, 0, 1000);
        FocusMinutes = Math.Clamp(FocusMinutes, 0, 24 * 60);
        FocusWeek ??= [];
        foreach (var old in FocusWeek.Keys.Where(d => d <= today.AddDays(-7) || d > today).ToList())
        {
            FocusWeek.Remove(old);
        }
        return this;
    }

    public void AddFocusRound(DateOnly today, TimeSpan length)
    {
        For(today);
        FocusRounds = Math.Min(FocusRounds + 1, 1000);
        FocusMinutes = Math.Min(FocusMinutes + (int)Math.Round(Math.Max(0, length.TotalMinutes)), 24 * 60);
        FocusWeek[today] = FocusMinutes;
    }
}

/// <summary>The end-of-day summary on the island: when it is due, and its text.</summary>
public static class DailySummary
{
    /// <summary>True from <paramref name="hour"/> (local, 0-23) on, once a day.</summary>
    public static bool IsDue(int hour, DateTime now, bool shownToday) =>
        !shownToday && hour is >= 0 and <= 23 && now.Hour >= hour;

    /// <summary>
    /// "5h 12m screen (Visual Studio Code) · 1h 15m focus · 6/8 water · 2 meetings".
    /// Parts with nothing to say are left out; null <paramref name="meetings"/> means the calendar isn't read.
    /// </summary>
    public static string Compose(double screenSeconds, string? topApp, int focusRounds, int focusMinutes, int glasses, int waterGoal, int? meetings,
        double yesterdaySeconds = 0)
    {
        var parts = new List<string>();
        if (screenSeconds >= 60)
        {
            string top = string.IsNullOrWhiteSpace(topApp) ? "" : $" ({Clip(topApp.Trim(), 24)})";
            parts.Add($"{ScreenTimeDay.Format(screenSeconds)} screen{top}{VersusYesterday(screenSeconds, yesterdaySeconds)}");
        }
        if (focusRounds > 0)
        {
            parts.Add($"{ScreenTimeDay.Format(focusMinutes * 60.0)} focus");
        }
        if (glasses > 0)
        {
            parts.Add(waterGoal > 0 ? $"{glasses}/{waterGoal} water" : $"{glasses} water");
        }
        if (meetings is > 0)
        {
            parts.Add($"{meetings} {(meetings == 1 ? "meeting" : "meetings")}");
        }
        return parts.Count > 0 ? string.Join(" · ", parts) : "A quiet day";
    }

    /// <summary>", 40m less than yesterday", ", 1h 5m more than yesterday", ", like yesterday" (within 5 min), or "" without a yesterday.</summary>
    public static string VersusYesterday(double today, double yesterday)
    {
        if (yesterday < 60 || today < 60)
        {
            return "";
        }
        double diff = today - yesterday;
        return Math.Abs(diff) < 5 * 60 ? ", like yesterday"
            : $", {ScreenTimeDay.Format(Math.Abs(diff))} {(diff < 0 ? "less" : "more")} than yesterday";
    }

    /// <summary>On Sundays, from the summary's hour, once.</summary>
    public static bool IsWeekDue(int hour, DateTime now, bool shownToday) =>
        now.DayOfWeek == DayOfWeek.Sunday && IsDue(hour, now, shownToday);

    /// <summary>
    /// "31h 20m screen, 4h 29m a day · 6h 15m focus · busiest Tue". <paramref name="screenDays"/>: the last 7 days'
    /// screen time, oldest first, ending today (as <see cref="ScreenTimeWeek.Last7"/> gives it).
    /// </summary>
    public static string ComposeWeek(double[] screenDays, IReadOnlyDictionary<DateOnly, int> focusMinutes, DateOnly today)
    {
        var parts = new List<string>();
        var used = screenDays.Select((s, i) => (Seconds: s, Day: today.AddDays(i - screenDays.Length + 1))).Where(d => d.Seconds >= 60).ToList();
        if (used.Count > 0)
        {
            double total = used.Sum(d => d.Seconds);
            parts.Add($"{ScreenTimeDay.Format(total)} screen, {ScreenTimeDay.Format(total / used.Count)} a day");
        }
        int focus = focusMinutes.Where(f => f.Key > today.AddDays(-7) && f.Key <= today).Sum(f => Math.Max(0, f.Value));
        if (focus > 0)
        {
            parts.Add($"{ScreenTimeDay.Format(focus * 60.0)} focus");
        }
        if (used.Count > 1)
        {
            var busiest = used.MaxBy(d => d.Seconds);
            parts.Add($"busiest {busiest.Day.ToString("ddd", System.Globalization.CultureInfo.CurrentCulture)}");
        }
        return parts.Count > 0 ? string.Join(" · ", parts) : "A quiet week";
    }

    static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

/// <summary>The morning briefing: the first time the PC is used in the morning, the day ahead in one line.</summary>
public static class MorningBriefing
{
    /// <summary>Mornings only (4:00 to noon), once a day.</summary>
    public static bool IsDue(DateTime now, bool shownToday) => !shownToday && now.Hour is >= 4 and < 12;

    /// <summary>
    /// "3 meetings, first at 10:00 · 28°, partly cloudy". Null <paramref name="meetings"/>: the calendar isn't read;
    /// null <paramref name="temperature"/>: no weather. Null when there is nothing to say.
    /// </summary>
    public static string? Compose(int? meetings, DateTimeOffset? firstAt, double? temperature, string? weather, IFormatProvider? culture = null)
    {
        var parts = new List<string>();
        if (meetings is { } n)
        {
            parts.Add(n switch
            {
                0 => "No meetings today",
                _ => $"{n} {(n == 1 ? "meeting" : "meetings")}{(firstAt is { } f ? $", first at {f.ToLocalTime().ToString("t", culture ?? System.Globalization.CultureInfo.CurrentCulture)}" : "")}",
            });
        }
        if (temperature is { } t)
        {
            string w = string.IsNullOrWhiteSpace(weather) ? "" : ", " + weather.Trim().ToLower(System.Globalization.CultureInfo.CurrentCulture);
            parts.Add($"{Math.Round(t)}°{w}");
        }
        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }
}
