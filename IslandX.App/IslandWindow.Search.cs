using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>What the Search page looks through, and what it does with a result. Nothing of it is in memory while the page is closed.</summary>
public partial class IslandWindow
{
    static string SearchPath => Path.Combine(SettingsStore.DefaultDirectory, "search.json");

    SearchSession? _search;

    void InitSearch()
    {
        var d = View.Dashboard;
        d.PageChanged += page => OpenSearch(page == DashPage.Search);
        d.SearchTyped += text => _search?.Type(text);
        d.SearchRun += Run;
        PreviewTextInput += (_, e) => e.Handled = _isExpanded && _dashboard && d.TypeToSearch(e.Text);
    }

    void OpenSearch(bool open)
    {
        _search?.Dispose();
        _search = null;
        if (open)
        {
            ShortcutAction[] own = [new("settings", "IslandX settings", ""), new("capture", "New note", "")];
            var actions = Shortcuts.All.Where(a => a.Id != "page.search")
                .Select(a => a.Id.StartsWith(Shortcuts.PagePrefix, StringComparison.Ordinal) ? a with { Name = $"{a.Name} page" } : a);
            _search = new(new([], [.. own, .. actions], SortedNotes(), _clips.Items.ToList()), InstalledApps.Read, SearchFolders, LoadSearchHistory());
            _search.Found += View.Dashboard.SetSearch;
            _ = _search.StartAsync();
        }
    }

    SearchHistory LoadSearchHistory() => (Load<SearchHistory>(SearchPath) ?? new()).Normalize();

    static IReadOnlyList<string> SearchFolders() =>
    [
        .. new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos }
            .Select(Environment.GetFolderPath),
        KnownFolders.Path(KnownFolders.Downloads) ?? "",
    ];

    void Run(SearchResult r)
    {
        if (r.Id is { } id)
        {
            var history = LoadSearchHistory();
            history.Use(id);
            Save(SearchPath, history);
        }
        switch (r.Kind)
        {
            case SearchKind.Note:
                View.Dashboard.ShowPage(DashPage.Notes);
                View.Dashboard.SetNotes(SortedNotes(), (Note)r.Item!, DateTimeOffset.Now, focusEditor: true);
                return;
            case SearchKind.Action when r.Value.StartsWith(Shortcuts.PagePrefix, StringComparison.Ordinal):
                RunShortcut(r.Value);
                return;
            case SearchKind.App or SearchKind.File or SearchKind.Web:
                Collapse(restoreFocus: false); // What opens takes the keyboard.
                OpenFound(r);
                return;
            case SearchKind.Action when r.Value == "settings":
                Collapse(restoreFocus: false);
                SettingsRequested?.Invoke();
                return;
            case SearchKind.Action when r.Value == "capture":
                NewNote();
                return;
        }
        if (r.Kind == SearchKind.Reminder)
        {
            AddReminderLine(r.Value);
        }
        else if (r.Kind == SearchKind.NewNote)
        {
            NewNote(r.Value);
        }
        Collapse(restoreFocus: true); // Back to the app in front, ready to paste an answer or a copy.
        switch (r.Kind)
        {
            case SearchKind.Answer: CopyText(r.Value); break;
            case SearchKind.Clip: CopyFromHistory((ClipboardItem)r.Item!); break;
            case SearchKind.Action: RunShortcut(r.Value); break;
            case SearchKind.Timer:
                _focus.SetMode(FocusMode.Timer, r.Length);
                _focus.Start(DateTimeOffset.Now);
                ArmFocus();
                SaySearch("Timer started", r.Detail, "\uE916");
                break;
            case SearchKind.Reminder: SaySearch("Reminder set", r.Detail, "\uE823"); break;
            case SearchKind.NewNote: SaySearch("Note saved", "", "\uE70B"); break;
        }
    }

    void SaySearch(string title, string value, string glyph) => PushActivity(new IslandActivity
    {
        Kind = "search",
        Priority = 2,
        Title = title,
        Value = value,
        Glyph = glyph,
        Tone = ActivityTone.Good,
        Duration = TimeSpan.FromSeconds(2),
        DismissOnOpen = true,
    });

    void CopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException e)
        {
            LogMessage?.Invoke($"Copying the answer failed: {e.Message}"); // Another app holds the clipboard.
        }
    }

    void OpenFound(SearchResult r)
    {
        try
        {
            if (r.Kind == SearchKind.App)
            {
                InstalledApps.Start(r.Value);
            }
            else if (r.Kind == SearchKind.File)
            {
                InstalledApps.Open(r.Value);
            }
            else
            {
                using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r.Value) { UseShellExecute = true });
            }
        }
        catch (Win32Exception e)
        {
            LogMessage?.Invoke($"Opening a search result failed: {e.Message}");
        }
    }
}
