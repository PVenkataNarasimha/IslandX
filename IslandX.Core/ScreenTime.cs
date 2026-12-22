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

    /// <summary>
    /// Seconds a distracting website's tab was in front, by its name in Settings ("youtube"). Only the
    /// listed sites are counted, and their time is part of the browser's: it doesn't add to the total.
    /// </summary>
    public Dictionary<string, double> Sites { get; set; } = [];

    public double TotalSeconds => Apps.Values.Sum(a => a.Seconds);

    /// <summary>
    /// Adds the span from <paramref name="start"/> to <paramref name="end"/> to an app.
    /// A span that started on an earlier day only counts from midnight, and the day starts over.
    /// </summary>
    public void Add(string key, string name, string path, DateTime start, DateTime end)
    {
        StartDay(DateOnly.FromDateTime(end));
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

    /// <summary>Moves to <paramref name="today"/>, starting the day over if it is a new one. True when it did.</summary>
    bool StartDay(DateOnly today)
    {
        Sites ??= [];
        if (Date == today)
        {
            return false;
        }
        Date = today;
        Apps = [];
        Hours = new double[24];
        Sites = [];
        return true;
    }

    /// <summary>Adds the span to a distracting site; a span from an earlier day counts from midnight.</summary>
    public void AddSite(string site, DateTime start, DateTime end)
    {
        StartDay(DateOnly.FromDateTime(end));
        if (end <= start || string.IsNullOrEmpty(site))
        {
            return;
        }
        if (start < end.Date)
        {
            start = end.Date;
        }
        Sites[site] = Sites.GetValueOrDefault(site) + (end - start).TotalSeconds;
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

    /// <summary>
    /// Seconds <paramref name="apps"/> (program file names, e.g. "discord.exe") and <paramref name="sites"/>
    /// (names from Settings, e.g. "youtube") were in front on <paramref name="today"/>.
    /// </summary>
    public static double Used(ScreenTimeDay day, DateOnly today, IEnumerable<string> apps, IEnumerable<string>? sites = null) =>
        day.Date != today ? 0
        : apps.Distinct().Sum(a => day.Apps.TryGetValue(a, out var u) ? u.Seconds : 0)
          + (sites ?? []).Distinct().Sum(s => day.Sites?.GetValueOrDefault(s) ?? 0);

    /// <summary>
    /// True when a limit is set, a distracting app or site is in front, the budget is used up,
    /// and the last reminder was at least <see cref="Cooldown"/> ago.
    /// </summary>
    public static bool ShouldRemind(int limitMinutes, bool distractingInFront, double usedSeconds, DateTime now, DateTime? lastReminder) =>
        limitMinutes > 0 && distractingInFront && usedSeconds >= limitMinutes * 60.0
        && (lastReminder is not { } last || now - last >= Cooldown || now < last);
}

/// <summary>Distracting websites, told apart by the browser tab's title ("Cat video - YouTube - Google Chrome").</summary>
public static class SiteMatch
{
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe", "arc.exe", "chromium.exe",
        "librewolf.exe", "waterfox.exe", "zen.exe", "floorp.exe", "thorium.exe", "yandex.exe", "whale.exe",
    };

    public static bool IsBrowser(string process) => Browsers.Contains(process);

    /// <summary>
    /// The listed site the window shows, or null: the window must be a browser's, and its title must
    /// contain the site's name as a word ("youtube" matches "Cats - YouTube" but not "MyYouTuber").
    /// </summary>
    public static string? Find(string process, string title, IEnumerable<string> sites) => IsBrowser(process) ? InTitle(title, sites) : null;

    /// <summary>The listed site whose name is a word of a browser window's title, or null.</summary>
    public static string? InTitle(string title, IEnumerable<string> sites)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }
        foreach (var site in sites)
        {
            if (string.IsNullOrEmpty(site))
            {
                continue; // "" is found everywhere: it would match every tab, or step past the title's end.
            }
            for (int i = title.IndexOf(site, StringComparison.OrdinalIgnoreCase); i >= 0; i = title.IndexOf(site, i + 1, StringComparison.OrdinalIgnoreCase))
            {
                int end = i + site.Length;
                if ((i == 0 || !char.IsLetterOrDigit(title[i - 1])) && (end == title.Length || !char.IsLetterOrDigit(title[end])))
                {
                    return site;
                }
            }
        }
        return null;
    }

    /// <summary>"https://www.YouTube.com/feed" and " YouTube " both become "youtube", "bbc.co.uk" becomes "bbc"; "x.com" stays "x.com" (too short to stand alone).</summary>
    public static List<string> Normalize(IEnumerable<string?>? sites) =>
        (sites ?? [])
            .Select(s => Name((s ?? "").Trim()))
            .Where(s => s.Length is > 0 and <= 100)
            .Distinct()
            .Take(200)
            .ToList();

    static string Name(string s)
    {
        s = s.ToLowerInvariant();
        foreach (var prefix in new[] { "https://", "http://", "www.", "m." })
        {
            if (s.StartsWith(prefix, StringComparison.Ordinal))
            {
                s = s[prefix.Length..];
            }
        }
        int slash = s.IndexOf('/');
        if (slash >= 0)
        {
            s = s[..slash];
        }
        // A domain becomes its name ("youtube.com" > "youtube", "cnn.com" > "cnn"), which is what tab titles
        // show, unless the name has one or two letters and would match ordinary words ("x.com", "ok.ru").
        int dot = s.IndexOf('.');
        if (!s.Contains(' ') && dot >= 3)
        {
            s = s[..dot];
        }
        return s.Trim();
    }
}
