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

    /// <summary>Moves to <paramref name="today"/>, clearing an older day. The file is untrusted: counts are kept sane.</summary>
    public TodayLog For(DateOnly today)
    {
        if (Date != today)
        {
            (Date, FocusRounds, FocusMinutes, SummaryShown) = (today, 0, 0, false);
        }
        FocusRounds = Math.Clamp(FocusRounds, 0, 1000);
        FocusMinutes = Math.Clamp(FocusMinutes, 0, 24 * 60);
        return this;
    }

    public void AddFocusRound(DateOnly today, TimeSpan length)
    {
        For(today);
        FocusRounds = Math.Min(FocusRounds + 1, 1000);
        FocusMinutes = Math.Min(FocusMinutes + (int)Math.Round(Math.Max(0, length.TotalMinutes)), 24 * 60);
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
    public static string Compose(double screenSeconds, string? topApp, int focusRounds, int focusMinutes, int glasses, int waterGoal, int? meetings)
    {
        var parts = new List<string>();
        if (screenSeconds >= 60)
        {
            string top = string.IsNullOrWhiteSpace(topApp) ? "" : $" ({Clip(topApp.Trim(), 24)})";
            parts.Add($"{ScreenTimeDay.Format(screenSeconds)} screen{top}");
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

    static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
