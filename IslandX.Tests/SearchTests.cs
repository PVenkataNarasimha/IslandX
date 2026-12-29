using System.Globalization;
using IslandX.Core;

namespace IslandX.Tests;

public class SearchTests
{
    /// <summary>It runs at every key pressed: no text may keep it busy.</summary>
    [Theory]
    [InlineData("timer ", "1")]
    [InlineData("timer ", "1 ")]
    [InlineData("timer ", "1h  ")]
    [InlineData("", "(")]
    [InlineData("", "1+")]
    [InlineData("", "1 in ")]
    [InlineData("remind ", "every mon, ")]
    public async Task Any_text_is_answered_at_once(string start, string repeated)
    {
        string text = (start + string.Concat(Enumerable.Repeat(repeated, Search.MaxLength)))[..(Search.MaxLength - 1)] + "!";
        await Task.Run(() => Search.Find(text, new([], [], [], []), new(), DateTime.Now, CultureInfo.InvariantCulture)).WaitAsync(TimeSpan.FromSeconds(2));
    }

    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    static readonly DateTime Now = new(2026, 12, 22, 14, 0, 0);

    static readonly SearchSources Things = new(
        [new("Visual Studio Code", "code"), new("Google Chrome", "chrome"), new("Settings", "settings"), new("Calculator", "calc"), new("Café Player", "cafe")],
        Shortcuts.All, [new Note { Text = "Shopping\nmilk and eggs" }], []);

    static IReadOnlyList<SearchResult> Find(string q, SearchHistory? history = null) => Search.Find(q, Things, history ?? new(), Now, English);

    [Theory]
    [InlineData("2+3*4", 14)]
    [InlineData("(2 + 3) × 4", 20)]
    [InlineData("10 / 4", 2.5)]
    [InlineData("-2^2", -4)]
    [InlineData("2^3^2", 512)]
    [InlineData("2^-1", 0.5)]
    [InlineData("5 x 3", 15)]
    [InlineData("15% of 240", 36)]
    [InlineData("240 + 18%", 283.2)]
    [InlineData("200 - 10%", 180)]
    [InlineData("50 * 10%", 5)]
    [InlineData("1,250 + 1,00,000", 101250)]
    [InlineData("1.5 + 1.5", 3)]
    [InlineData("18%", 0.18)]
    public void Sums(string text, double answer) => Assert.Equal(answer, Calculator.Evaluate(text, English)!.Value, 9);

    [Theory]
    [InlineData("")]
    [InlineData("42")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("2+3)")]
    [InlineData("5/0")]
    [InlineData("xbox")]
    [InlineData("7zip")]
    [InlineData("1.2.3 + 1")]
    [InlineData("offer")]
    public void NotSums(string text) => Assert.Null(Calculator.Evaluate(text, English));

    [Fact]
    public void NumbersAsTheCultureWritesThem()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal(1234.5, Calculator.Evaluate("1.234,5 + 0", german));
        Assert.Equal(3, Calculator.Evaluate("1.5 + 1,5", german));
        Assert.Equal("1.234,5", Calculator.Format(1234.5, german));
        Assert.Equal("0.3", Calculator.Format(0.1 + 0.2, English));
        Assert.Equal("1234.5", Calculator.Format(1234.5, English, grouped: false));
    }

    [Fact]
    public void ManyBracketsAreNoTrouble() => Assert.Null(Calculator.Evaluate(new string('(', 200), English));

    [Theory]
    [InlineData("10 km in mi", "6.21371 mi")]
    [InlineData("72 f to c", "22.2222 °C")]
    [InlineData("-40 c in f", "-40 °F")]
    [InlineData("5 in to cm", "12.7 cm")]
    [InlineData("6 feet to metres", "1.8288 m")]
    [InlineData("2 gb in mb", "2000 MB")]
    [InlineData("90 minutes to h", "1.5 h")]
    public void Conversions(string text, string answer)
    {
        var first = Find(text)[0];
        Assert.Equal((SearchKind.Answer, answer, answer), (first.Kind, first.Title, first.Value));
    }

    [Theory]
    [InlineData("10 km in kg")]
    [InlineData("10 parrots in mi")]
    [InlineData("back to school")]
    public void NotConversions(string text) => Assert.DoesNotContain(Find(text), r => r.Kind == SearchKind.Answer);

    [Theory]
    [InlineData("timer 10", 600)]
    [InlineData("timer for 45s", 45)]
    [InlineData("timer 1h 30m", 5400)]
    [InlineData("5 min timer", 300)]
    [InlineData("timer 10 20", null)]
    [InlineData("timer 0", null)]
    [InlineData("timer 25h", null)]
    [InlineData("timer", null)]
    [InlineData("10 min", null)]
    public void Timers(string text, int? seconds) => Assert.Equal(seconds, (int?)Search.TimerLength(text)?.TotalSeconds);

    [Fact]
    public void ATimerSaysWhenItEnds()
    {
        var first = Find("timer 1h 30m")[0];
        Assert.Equal((SearchKind.Timer, "Start a timer for 1 h 30 min"), (first.Kind, first.Title));
        Assert.Equal(TimeSpan.FromMinutes(90), first.Length);
        Assert.Contains("3:30", first.Detail);
    }

    [Fact]
    public void RemindersAndNotes()
    {
        var reminder = Find("remind tomorrow 9:30 standup")[0];
        Assert.Equal((SearchKind.Reminder, "Remind me: standup", "remind tomorrow 9:30 standup"), (reminder.Kind, reminder.Title, reminder.Value));
        Assert.StartsWith("Tomorrow", reminder.Detail);
        var note = Find("note buy a cable")[0];
        Assert.Equal((SearchKind.NewNote, "buy a cable"), (note.Kind, note.Value));
        Assert.DoesNotContain(Find("notes"), r => r.Kind == SearchKind.NewNote);
    }

    [Theory]
    [InlineData("chrome", "Google Chrome", 80)]
    [InlineData("goo", "Google Chrome", 90)]
    [InlineData("settings", "Settings", 100)]
    [InlineData("vsc", "Visual Studio Code", 70)]
    [InlineData("hub", "GitHub", 80)]
    [InlineData("cafe", "Café Player", 90)]
    [InlineData("code visual", "Visual Studio Code", 50)]
    [InlineData("hrom", "Google Chrome", 60)]
    [InlineData("zzz", "Google Chrome", 0)]
    [InlineData("", "Google Chrome", 0)]
    public void Scores(string query, string name, int score) => Assert.Equal(score, Search.Score(query, name));

    [Fact]
    public void AppsComeFirstAndTheWebLast()
    {
        var found = Find("chrome");
        Assert.Equal((SearchKind.App, "chrome"), (found[0].Kind, found[0].Value));
        Assert.Equal((SearchKind.Web, "https://www.google.com/search?q=chrome"), (found[^1].Kind, found[^1].Value));
        Assert.Equal("https://www.google.com/search?q=a%26b%20c", Find("a&b c")[^1].Value);
    }

    [Fact]
    public void WhatTheAppCanDoIsFound()
    {
        var pair = Find("pair")[0];
        Assert.Equal((SearchKind.Action, "Pair a phone", "phone.pair"), (pair.Kind, pair.Title, pair.Value));
    }

    [Fact]
    public void WhatWasChosenBeforeComesFirst()
    {
        var history = new SearchHistory();
        Assert.Empty(Find("", history));
        Assert.Equal("Calculator", Find("ca", history)[0].Title); // The shorter of two that fit as well.
        history.Use("app:cafe");
        history.Use("do:mic.mute");
        Assert.Equal(["Mute or unmute the microphone", "Café Player"], Find("", history).Select(r => r.Title));
        Assert.Equal("Café Player", Find("ca", history)[0].Title);
    }

    [Fact]
    public void TheHistoryStaysShortAndClean()
    {
        var history = new SearchHistory { Recent = null! };
        history.Normalize();
        for (int i = 0; i < 100; i++)
        {
            history.Use($"app:{i}");
        }
        history.Use("app:99");
        Assert.Equal(SearchHistory.Most, history.Recent.Count);
        Assert.Equal("app:99", history.Recent[0]);
        Assert.Single(history.Recent, "app:99");
    }

    [Fact]
    public void NotesMatchOnWhatIsInThem()
    {
        var note = Find("eggs").First(r => r.Kind == SearchKind.Note);
        Assert.Equal("Shopping", note.Title);
        Assert.Same(Things.Notes[0], note.Item);
    }

    [Fact]
    public void FilesAreFoundByNameWithoutTheHiddenOnes()
    {
        string root = Directory.CreateTempSubdirectory("islandx-find").FullName;
        try
        {
            foreach (string file in new[] { "report.pdf", "work/annual report.docx", "node_modules/report.js", ".secret/report.txt", "work/other.txt" })
            {
                string path = Path.Combine(root, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "");
            }
            var found = FileFinder.Find([root, Path.Combine(root, "work"), Path.Combine(root, "missing")], "report", 10, default);
            Assert.Equal(["report.pdf", "annual report.docx"], found.Select(f => Path.GetFileName(f)!));
            Assert.Equal(["report.pdf"], FileFinder.Find([root], "report.pdf", 10, default).Select(f => Path.GetFileName(f)!));
            Assert.Empty(FileFinder.Find([root], "r", 10, default));
            Assert.Empty(FileFinder.Find([root], "report", 10, new CancellationToken(true)));

            var results = Search.WithFiles(Find("report"), found);
            Assert.Equal(SearchKind.File, results[^2].Kind);
            Assert.Equal(SearchKind.Web, results[^1].Kind);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TheUsersFoldersThemselvesAreFoundToo()
    {
        string root = Directory.CreateTempSubdirectory("islandx-find").FullName;
        try
        {
            string downloads = Directory.CreateDirectory(Path.Combine(root, "Downloads")).FullName, file = Path.Combine(downloads, "downloads.txt");
            File.WriteAllText(file, "");
            // Given twice, once with a separator at its end, and inside another one.
            Assert.Equal([downloads, file], FileFinder.Find([root, downloads + Path.DirectorySeparatorChar, downloads, ""], "downloads", 10, default));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

/// <summary>Enter while the apps are still being read: Windows needs a second or more to list them.</summary>
public sealed class SearchSessionTests : IDisposable
{
    static readonly SearchApp Notepad = new("Notepad", "notepad");

    readonly TaskCompletionSource<IReadOnlyList<SearchApp>> _apps = new();
    readonly TaskCompletionSource<SearchResult> _ran = new();
    readonly string _folder = Directory.CreateTempSubdirectory("islandx-session").FullName;

    SearchSession Open(string typed, params SearchApp[] known)
    {
        var session = new SearchSession(new(known, Shortcuts.All, [], []), () => _apps.Task.GetAwaiter().GetResult(), () => [_folder], new());
        session.Start();
        session.Type(typed);
        return session;
    }

    Task<SearchResult> Ran => _ran.Task.WaitAsync(TimeSpan.FromSeconds(10));

    public void Dispose()
    {
        _apps.TrySetResult([]);
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("notepad", SearchKind.Web)] // What there is until then.
    [InlineData("note", SearchKind.Action)]
    public async Task EnterWaitsForTheApps(string typed, SearchKind before)
    {
        using var session = Open(typed);
        IReadOnlyList<SearchResult> shown = [];
        session.Found += found => shown = found;
        session.Type(typed);
        Assert.Equal(before, shown[0].Kind);
        session.Enter(r => _ran.TrySetResult(r));
        Assert.False(_ran.Task.IsCompleted);
        _apps.SetResult([Notepad]);
        Assert.Equal((SearchKind.App, "notepad"), ((await Ran).Kind, (await Ran).Value));
    }

    [Theory]
    [InlineData("notepad", SearchKind.App)] // Known from the last time.
    [InlineData("2+3", SearchKind.Answer)]
    public void EnterWaitsForNothingThatComesLater(string typed, SearchKind expected)
    {
        using var session = Open(typed, Notepad);
        SearchResult? ran = null;
        session.Enter(r => ran = r);
        Assert.Equal(expected, ran?.Kind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingOrAnotherLetterCallsItOff(bool close)
    {
        using var session = Open("notepad");
        session.Enter(r => _ran.TrySetResult(r));
        if (close)
        {
            session.Dispose();
        }
        else
        {
            session.Type("notepad+");
        }
        _apps.SetResult([Notepad]);
        await Task.Delay(400);
        Assert.False(_ran.Task.IsCompleted);
    }

    [Fact]
    public async Task AFileComesBeforeTheWeb()
    {
        File.WriteAllText(Path.Combine(_folder, "annual report.txt"), "");
        _apps.SetResult([Notepad]);
        using var session = Open("annual");
        session.Enter(r => _ran.TrySetResult(r));
        Assert.Equal((SearchKind.File, "annual report.txt"), ((await Ran).Kind, (await Ran).Title));
    }

    [Fact]
    public async Task WithoutAppsTheRestWorks()
    {
        _apps.SetException(new IOException("No Start menu."));
        using var session = Open("notepad");
        session.Enter(r => _ran.TrySetResult(r));
        Assert.Equal(SearchKind.Web, (await Ran).Kind);
    }
}

public class DesktopEntryTests
{
    const string Files = "# made by hand\n[Desktop Entry]\nType=Application\nName=Files\nName[de]=Dateien\nName[pt_BR]=Arquivos\nExec=nautilus\n[Desktop Action new]\nName=New window";

    static string? Name(string text, string language = "en_US", string desktops = "ubuntu:GNOME") => DesktopEntry.AppName(text.Split('\n'), language, desktops);

    [Fact]
    public void NamesInTheUsersLanguage()
    {
        Assert.Equal("Files", Name(Files));
        Assert.Equal("Dateien", Name(Files, "de_AT"));
        Assert.Equal("Arquivos", Name(Files, "pt_BR"));
    }

    [Theory]
    [InlineData("NoDisplay=true", false)]
    [InlineData("Hidden=true", false)]
    [InlineData("OnlyShowIn=KDE;XFCE;", false)]
    [InlineData("OnlyShowIn=GNOME;Unity;", true)]
    [InlineData("NotShowIn=GNOME;", false)]
    [InlineData("NotShowIn=KDE;", true)]
    [InlineData("Terminal=false", true)]
    public void OnlyWhatTheAppListShows(string line, bool shown) => Assert.Equal(shown, Name(Files.Replace("Exec", line + "\nExec")) is not null);

    [Fact]
    public void NotApps()
    {
        Assert.Null(Name("[Desktop Entry]\nType=Link\nName=Web"));
        Assert.Null(Name("nonsense"));
        Assert.Null(Name("[Desktop Entry]\nType=Application"));
    }
}
