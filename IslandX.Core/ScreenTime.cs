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
