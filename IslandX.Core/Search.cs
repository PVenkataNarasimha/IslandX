using System.Globalization;
using System.Text.RegularExpressions;

namespace IslandX.Core;

public enum SearchKind { Answer, Timer, Reminder, NewNote, App, Action, Note, Clip, File, Web }

/// <summary>One line of the Search page.</summary>
/// <param name="Value">What Enter needs: the text to copy, the app, action or file to open, the reminder's line, the page to visit.</param>
/// <param name="Item">The note or the copy itself.</param>
public sealed record SearchResult(SearchKind Kind, string Title, string Detail, string Value = "", object? Item = null)
{
    /// <summary>How long a timer runs.</summary>
    public TimeSpan Length { get; init; }

    /// <summary>What <see cref="SearchHistory"/> remembers; null for what isn't remembered (sums, notes, copies, files).</summary>
    public string? Id => Kind switch { SearchKind.App => $"app:{Value}", SearchKind.Action => $"do:{Value}", _ => null };
}

/// <summary>An installed app: its name, and what the system opens it by.</summary>
public sealed record SearchApp(string Name, string Id);

/// <summary>What Search looks through, read when the page opens and dropped when it closes.</summary>
public sealed record SearchSources(IReadOnlyList<SearchApp> Apps, IReadOnlyList<ShortcutAction> Actions, IReadOnlyList<Note> Notes, IReadOnlyList<ClipboardItem> Clips);

/// <summary>The apps and actions chosen in Search, the last one first: they come first next time. On this PC only (search.json).</summary>
public sealed class SearchHistory
{
    public const int Most = 30;

    public List<string> Recent { get; set; } = [];

    /// <summary>The file is untrusted: only so many, and none too long.</summary>
    public SearchHistory Normalize()
    {
        Recent = [.. (Recent ?? []).Where(r => r is { Length: > 0 and <= 500 }).Distinct().Take(Most)];
        return this;
    }

    public void Use(string id)
    {
        Recent.Remove(id);
        Recent.Insert(0, id);
        Normalize();
    }

    /// <summary>0 for something never chosen, more the later it was.</summary>
    internal int Bonus(string? id) => id is not null && Recent.IndexOf(id) is >= 0 and var at ? Math.Max(1, 12 - at) : 0;
}

/// <summary>
/// The Search page: one box that opens apps, finds notes, copies and files, does sums and conversions, starts a
/// timer, and writes a reminder or a note. The same on every system; the apps only draw it and do what is chosen.
/// </summary>
public static partial class Search
{
    public const int MaxResults = 8, MaxLength = 200;

    /// <summary>What to show for <paramref name="query"/>, the best first, so Enter does the likely thing. Files are added later, by <see cref="WithFiles"/>.</summary>
    public static IReadOnlyList<SearchResult> Find(string? query, SearchSources from, SearchHistory history, DateTime now, CultureInfo culture)
    {
        string q = (query ?? "").Trim();
        var things = from.Apps.Select(a => new SearchResult(SearchKind.App, a.Name, "App", a.Id))
            .Concat(from.Actions.Select(a => new SearchResult(SearchKind.Action, a.Name, a.Id.StartsWith(Shortcuts.PagePrefix, StringComparison.Ordinal) ? "Page" : "Action", a.Id)));
        if (q.Length == 0)
        {
            return [.. things.Select(t => (t, Bonus: history.Bonus(t.Id))).Where(t => t.Bonus > 0).OrderByDescending(t => t.Bonus).Select(t => t.t).DistinctBy(t => t.Id).Take(MaxResults)];
        }
        var results = new List<SearchResult>(Answers(q, now, culture));
        bool answered = results.Count > 0;

        // Notes and copies match on what is in them, so they come after an app or action of that name.
        var matches = things.Select(t => (t, Score: Score(q, t.Title) is > 0 and var s ? s + history.Bonus(t.Id) + (t.Kind == SearchKind.App ? 2 : 0) : 0))
            .Concat(from.Notes.Select(n => (new SearchResult(SearchKind.Note, NoteSummary.Of(n.Text).Title, "Note", Item: n), Inside(q, n.Text, 45))))
            .Concat(from.Clips.Select(c => (new SearchResult(SearchKind.Clip, c.Label, "Copied earlier", Item: c), Inside(q, c.Kind == ClipKind.Text ? c.Text : c.Label, 40))))
            .Where(m => m.Item2 > 0).OrderByDescending(m => m.Item2).ThenBy(m => m.Item1.Title.Length);
        results.AddRange(matches.Select(m => m.Item1).DistinctBy(r => (r.Kind, r.Title, r.Item is Note ? r.Item : null)).Take(MaxResults - 1 - results.Count));
        if (!answered)
        {
            results.Add(new(SearchKind.Web, $"Search the web for “{q}”", "Opens your browser", "https://www.google.com/search?q=" + Uri.EscapeDataString(q)));
        }
        return results;
    }

    /// <summary>The results with the files found meanwhile, after everything else but the web.</summary>
    public static IReadOnlyList<SearchResult> WithFiles(IReadOnlyList<SearchResult> results, IReadOnlyList<string> files)
    {
        var web = results.Where(r => r.Kind == SearchKind.Web);
        var others = results.Where(r => r.Kind != SearchKind.Web).ToList();
        return [.. others, .. files.Take(Math.Max(2, MaxResults - 1 - others.Count)).Select(f => new SearchResult(SearchKind.File, Path.GetFileName(f), FolderOf(f), f)), .. web];
    }

    /// <summary>The folder a file is in, without the start that is the same for all of the user's files.</summary>
    static string FolderOf(string path)
    {
        string folder = Path.GetDirectoryName(path) ?? "", home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + Path.DirectorySeparatorChar;
        return folder.StartsWith(home, StringComparison.Ordinal) ? folder[home.Length..] : folder;
    }

    /// <summary>What the text itself asks for: a sum, a conversion, a timer, a reminder or a note.</summary>
    static IEnumerable<SearchResult> Answers(string q, DateTime now, CultureInfo culture)
    {
        if (Calculator.Evaluate(q.TrimEnd('=', ' '), culture) is { } sum)
        {
            yield return new(SearchKind.Answer, Calculator.Format(sum, culture), "Enter copies the answer", Calculator.Format(sum, culture, grouped: false));
        }
        if (Convert(q, culture) is { } converted)
        {
            yield return converted;
        }
        if (TimerLength(q) is { } length)
        {
            yield return new(SearchKind.Timer, $"Start a timer for {Spoken(length)}", $"Until {(now + length).ToString("t", culture)}") { Length = length };
        }
        if (NoteReminder.Parse(q, now) is { } reminder && reminder.Text.Length > 0)
        {
            string when = reminder.At.Date == now.Date ? reminder.At.ToString("t", culture)
                : reminder.At.Date == now.Date.AddDays(1) ? $"Tomorrow, {reminder.At.ToString("t", culture)}" : reminder.At.ToString("ddd d MMM, ", culture) + reminder.At.ToString("t", culture);
            yield return new(SearchKind.Reminder, $"Remind me: {reminder.Text}", reminder.Repeats ? $"{when}, and again on its days" : when, q);
        }
        if (NewNote().Match(q) is { Success: true } note)
        {
            yield return new(SearchKind.NewNote, $"New note: {note.Groups[1].Value}", "Enter saves it in Notes", note.Groups[1].Value);
        }
    }

    [GeneratedRegex(@"^note:?\s+(\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex NewNote();

    // Timers

    [GeneratedRegex(@"^(?:timer\s+(?:for\s+)?(?<for>.+)|(?<for>.+?)\s+timer)$", RegexOptions.IgnoreCase)]
    private static partial Regex Timer();

    // (?>: each length is read one way only, the longest unit first. Trying every way takes forever for a long row of digits.
    [GeneratedRegex(@"^(?>(?<n>\d{1,4})\s*(?<u>hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)?\s*)+$", RegexOptions.IgnoreCase)]
    private static partial Regex Lengths();

    /// <summary>"timer 10", "timer 1h 30m", "5 min timer". Minutes when no unit is given; at most a day.</summary>
    public static TimeSpan? TimerLength(string text)
    {
        if (Timer().Match(text) is not { Success: true } timer || Lengths().Match(timer.Groups["for"].Value) is not { Success: true } m)
        {
            return null;
        }
        var numbers = m.Groups["n"].Captures;
        var units = m.Groups["u"].Captures;
        if (units.Count != numbers.Count && numbers.Count > 1)
        {
            return null; // "10 20": which is which?
        }
        double seconds = 0;
        for (int i = 0; i < numbers.Count; i++)
        {
            char unit = units.Count > 0 ? char.ToLowerInvariant(units[i].Value[0]) : 'm';
            seconds += int.Parse(numbers[i].Value, CultureInfo.InvariantCulture) * (unit switch { 'h' => 3600, 's' => 1, _ => 60 });
        }
        return seconds is >= 1 and <= 86400 ? TimeSpan.FromSeconds(seconds) : null;
    }

    static string Spoken(TimeSpan t) => string.Join(' ', new[]
    {
        (int)t.TotalHours is > 0 and var h ? $"{h} h" : "", t.Minutes > 0 ? $"{t.Minutes} min" : "", t.Seconds > 0 ? $"{t.Seconds} s" : "",
    }.Where(s => s.Length > 0));

    // Conversions

    [GeneratedRegex(@"^(?<n>[-−]?[\d.,]+)\s*(?<from>[^\d\s].*?)\s+(?:in|to|as|into)\s+(?<to>\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Conversion();

    /// <summary>Other ways to write a unit than its name and symbol in <see cref="Units"/>.</summary>
    static readonly Dictionary<string, string> UnitNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["c"] = "°C", ["f"] = "°F", ["feet"] = "ft", ["inches"] = "in", ["meter"] = "m", ["kilometer"] = "km", ["centimeter"] = "cm", ["millimeter"] = "mm",
        ["kilo"] = "kg", ["ton"] = "t", ["liter"] = "L", ["milliliter"] = "mL", ["m3"] = "m³", ["cubic meter"] = "m³", ["teaspoon"] = "tsp", ["tablespoon"] = "tbsp",
        ["fluid ounce"] = "fl oz", ["floz"] = "fl oz", ["gallon"] = "gal", ["kmh"] = "km/h", ["kph"] = "km/h", ["sec"] = "s", ["hr"] = "h", ["lbs"] = "lb",
    };

    static SearchResult? Convert(string q, CultureInfo culture)
    {
        if (Conversion().Match(q) is not { Success: true } m || !Calculator.TryNumber(m.Groups["n"].Value.TrimStart('-', '−'), culture, out double n)
            || FindUnit(m.Groups["from"].Value) is not { } from || FindUnit(m.Groups["to"].Value) is not { } to || from.Kind != to.Kind)
        {
            return null;
        }
        n = m.Groups["n"].Value[0] is '-' or '−' ? -n : n;
        string answer = $"{Units.Format(Units.Convert(n, from.Unit, to.Unit, from.Kind.Name))} {to.Unit.Symbol}";
        return new(SearchKind.Answer, answer, $"{Units.Format(n)} {from.Unit.Symbol} · Enter copies the answer", answer);
    }

    static (UnitCategory Kind, Unit Unit)? FindUnit(string name)
    {
        name = name.Trim();
        // The symbol as written first: a "Mb" isn't an "MB", but someone who types "mb" means one.
        foreach (var compare in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase })
        {
            foreach (string spelling in name.EndsWith('s') && name.Length > 2 ? new[] { name, name[..^1] } : [name])
            {
                string symbol = UnitNames.GetValueOrDefault(spelling, spelling);
                foreach (var kind in Units.All)
                {
                    if (kind.Units.FirstOrDefault(u => u.Symbol.Equals(symbol, compare) || u.Name.Equals(symbol, StringComparison.OrdinalIgnoreCase)) is { } unit)
                    {
                        return (kind, unit);
                    }
                }
            }
        }
        return null;
    }

    // Matching

    /// <summary>
    /// How well a name fits what was typed, 0 for not at all: the whole name, its start, the start of its words
    /// ("code" or "vsc" for Visual Studio Code), then anywhere in it. Capitals and accents don't matter.
    /// </summary>
    public static int Score(string query, string name)
    {
        query = query.Trim();
        if (query.Length == 0 || name.Length == 0)
        {
            return 0;
        }
        int at = IndexOf(name, query);
        if (at == 0)
        {
            return IndexOf(query, name) == 0 ? 100 : 90;
        }
        if (at > 0 && IsWordStart(name, at))
        {
            return 80;
        }
        if (query.Length is >= 2 and <= 6 && IndexOf(Initials(name), query) == 0)
        {
            return 70;
        }
        if (at > 0 && query.Length >= 2)
        {
            return 60;
        }
        // Several words, in any order: "settings display".
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 && words.All(w => IndexOf(name, w) is >= 0 and var i && (i == 0 || IsWordStart(name, i))) ? 50 : 0;
    }

    /// <summary>For long texts, which have every short run of letters in them somewhere: from three letters on.</summary>
    static int Inside(string query, string text, int score) => query.Length >= 3 && IndexOf(text, query) >= 0 ? score : 0;

    static int IndexOf(string text, string part) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, part, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    static bool IsWordStart(string name, int at) =>
        !char.IsLetterOrDigit(name[at - 1]) || (char.IsUpper(name[at]) && char.IsLower(name[at - 1])); // "GitHub"

    static string Initials(string name) => string.Concat(Enumerable.Range(0, name.Length).Where(i => char.IsLetterOrDigit(name[i]) && (i == 0 || IsWordStart(name, i))).Select(i => name[i]));
}

/// <summary>
/// One visit to the Search page: made when it opens, dropped when it closes, so nothing of it stays in memory.
/// The list of apps and the files are read off the calling thread; <see cref="Found"/> comes on it.
/// </summary>
public sealed class SearchSession(SearchSources from, Func<IReadOnlyList<SearchApp>> readApps, Func<IReadOnlyList<string>> folders, SearchHistory history) : IDisposable
{
    /// <summary>Files are looked for once the typing pauses.</summary>
    static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(180);

    SearchSources _from = from;
    CancellationTokenSource _stop = new();
    Task _apps = Task.CompletedTask, _files = Task.CompletedTask;
    IReadOnlyList<SearchResult> _results = [];
    string _text = "";
    bool _closed;

    /// <summary>What to show now; it can come more than once for a text, as apps and files are found.</summary>
    public event Action<IReadOnlyList<SearchResult>>? Found;

    /// <summary>Starts with what was chosen lately. Apps join once they are read.</summary>
    public void Start()
    {
        Type(_text);
        _apps = ReadAppsAsync();
    }

    public void Type(string text)
    {
        _stop.Cancel();
        _stop.Dispose();
        _stop = new();
        _text = text;
        Show(Search.Find(text, _from, history, DateTime.Now, CultureInfo.CurrentCulture));
        _files = FindFilesAsync(text, _results, _stop.Token);
    }

    /// <summary>
    /// Enter: runs the first result. What is still being read and could come before it is waited for, so typing fast
    /// opens the app and not a web search for its name. Another letter, or closing the page, calls it off.
    /// </summary>
    public async void Enter(Action<SearchResult> run)
    {
        string text = _text;
        if (NothingButWeb || (_from.Apps.Count == 0 && _results[0].Kind > SearchKind.App))
        {
            await Task.WhenAny(_apps); // Not the task itself: when reading the apps failed, the rest still works.
            if (NothingButWeb)
            {
                await Task.WhenAny(_files);
            }
        }
        if (!_closed && text == _text && _results.Count > 0)
        {
            run(_results[0]);
        }
    }

    bool NothingButWeb => _results is [] or [{ Kind: SearchKind.Web }];

    async Task ReadAppsAsync()
    {
        var apps = await Task.Run(readApps);
        if (!_closed)
        {
            _from = _from with { Apps = apps };
            Type(_text);
        }
    }

    async Task FindFilesAsync(string text, IReadOnlyList<SearchResult> others, CancellationToken stop)
    {
        if (text.Trim().Length < 2 || others.Any(r => r.Kind < SearchKind.App))
        {
            return; // A sum or a reminder isn't the name of a file.
        }
        try
        {
            await Task.Delay(Pause, stop);
            var files = await Task.Run(() => FileFinder.Find(folders(), text, Search.MaxResults, stop), stop);
            if (!stop.IsCancellationRequested && files.Count > 0)
            {
                Show(Search.WithFiles(others, files));
            }
        }
        catch (OperationCanceledException)
        {
            // Another letter was typed, or the page closed.
        }
    }

    void Show(IReadOnlyList<SearchResult> results)
    {
        _results = results;
        Found?.Invoke(results);
    }

    public void Dispose()
    {
        _closed = true;
        _stop.Cancel();
        Found = null;
    }
}
