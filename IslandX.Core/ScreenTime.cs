namespace IslandX.Core;

/// <summary>Time one app spent in front today.</summary>
public sealed class AppUsage
{
    /// <summary>Friendly name ("Visual Studio Code"); the key is the file name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Full path of the program, for its icon.</summary>
    public string Path { get; set; } = "";

    public double Seconds { get; set; }
}

/// <summary>
/// Today's screen time: how long each app was the window in front, and how
/// much of each hour was used. Stored on this PC only (screentime.json);
/// only today is kept. Times are local.
/// </summary>
public sealed class ScreenTimeDay
{
    public DateOnly Date { get; set; }

    /// <summary>Key: lower-case program file name ("code.exe").</summary>
    public Dictionary<string, AppUsage> Apps { get; set; } = [];

    /// <summary>Seconds used in each hour of the day (24 values).</summary>
    public double[] Hours { get; set; } = new double[24];

    public double TotalSeconds => Apps.Values.Sum(a => a.Seconds);

    /// <summary>
    /// Adds the span from <paramref name="start"/> to <paramref name="end"/> to an app.
    /// A span that started on an earlier day only counts from midnight, and the day starts over.
    /// </summary>
    public void Add(string key, string name, string path, DateTime start, DateTime end)
    {
        var today = DateOnly.FromDateTime(end);
        if (Date != today)
        {
            Date = today;
            Apps = [];
            Hours = new double[24];
        }
        if (end <= start || string.IsNullOrEmpty(key))
        {
            return;
        }
        if (start < end.Date)
        {
            start = end.Date;
        }
        if (Hours is not { Length: 24 })
        {
            Hours = new double[24]; // The file is untrusted.
        }
        if (!Apps.TryGetValue(key, out var app))
        {
            Apps[key] = app = new AppUsage();
        }
        app.Name = name.Length > 0 ? name : key;
        app.Path = path;
        app.Seconds += (end - start).TotalSeconds;
        for (var t = start; t < end;)
        {
            var hourEnd = t.Date.AddHours(t.Hour + 1);
            var stop = hourEnd < end ? hourEnd : end;
            Hours[t.Hour] += (stop - t).TotalSeconds;
            t = stop;
        }
    }

    public IEnumerable<AppUsage> Top(int count) => Apps.Values.OrderByDescending(a => a.Seconds).Take(count);

    /// <summary>"4h 24m", "12m", "0m".</summary>
    public static string Format(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m";
    }
}

/// <summary>Daily totals for the last week (screentime-week.json), kept on this PC only.</summary>
public sealed class ScreenTimeWeek
{
    public Dictionary<DateOnly, double> Days { get; set; } = [];

    /// <summary>Records a day's total and forgets days older than a week before <paramref name="day"/>.</summary>
    public void Record(DateOnly day, double seconds)
    {
        Days ??= [];
        if (day != default)
        {
            Days[day] = Math.Max(0, seconds);
        }
        foreach (var old in Days.Keys.Where(d => d <= day.AddDays(-7)).ToList())
        {
            Days.Remove(old);
        }
    }

    /// <summary>Seven totals, oldest first, ending with <paramref name="today"/>; days without data are 0.</summary>
    public double[] Last7(DateOnly today) =>
        [.. Enumerable.Range(0, 7).Select(i => Days is not null && Days.TryGetValue(today.AddDays(i - 6), out double s) ? s : 0)];
}

/// <summary>When to tell the user that today's screen time passed their limit.</summary>
public static class ScreenTimeLimit
{
    /// <summary>True once a day: a limit is set, today passed it, and today wasn't announced yet.</summary>
    public static bool ShouldAlert(int limitMinutes, double todaySeconds, DateOnly today, DateOnly? alerted) =>
        limitMinutes > 0 && todaySeconds >= limitMinutes * 60.0 && alerted != today;
}

/// <summary>A daily time budget the distracting apps share.</summary>
public static class AppLimit
{
    /// <summary>The least time between two reminders while the budget is used up.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    /// <summary>Seconds <paramref name="apps"/> (program file names, e.g. "discord.exe") were in front on <paramref name="today"/>.</summary>
    public static double Used(ScreenTimeDay day, DateOnly today, IEnumerable<string> apps) =>
        day.Date != today ? 0 : apps.Distinct().Sum(a => day.Apps.TryGetValue(a, out var u) ? u.Seconds : 0);

    /// <summary>
    /// True when a limit is set, the app in front (<paramref name="front"/>) is one of <paramref name="apps"/>,
    /// the budget is used up, and the last reminder was at least <see cref="Cooldown"/> ago.
    /// </summary>
    public static bool ShouldRemind(int limitMinutes, string? front, IReadOnlyCollection<string> apps, double usedSeconds, DateTime now, DateTime? lastReminder) =>
        limitMinutes > 0 && front is not null && apps.Contains(front) && usedSeconds >= limitMinutes * 60.0
        && (lastReminder is not { } last || now - last >= Cooldown || now < last);
}
