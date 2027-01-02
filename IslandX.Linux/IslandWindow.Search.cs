using Avalonia.Input.Platform;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>What the Search page looks through, and what it does with a result. Nothing of it is in memory while the page is closed.</summary>
sealed partial class IslandWindow
{
    static readonly string SearchPath = Path.Combine(SettingsStore.DefaultDirectory, "search.json");

    SearchSession? _search;

    static SearchHistory LoadSearchHistory() => (SafeFile.Read<SearchHistory>(SearchPath) ?? new()).Normalize();

    void OpenSearch(bool open)
    {
        if (open == _search is not null)
        {
            return;
        }
        if (!open)
        {
            _search!.Dispose();
            _search = null;
            _dash.SearchView.Show([]);
            return;
        }
        var actions = DesktopShortcuts.Actions.Where(a => a.Id is not ("open" or "page.search")).Prepend(new("settings", "IslandX settings", ""));
        var folders = new Lazy<IReadOnlyList<string>>(SearchFolders);
        _search = new(new([], [.. actions], [.. _notes.All], [.. _clips.Items]), InstalledApps.Read, () => folders.Value, LoadSearchHistory());
        _search.Found += found => _dash.SearchView.Show(found);
        _dash.SearchView.Enter();
        _search.Start();
    }

    /// <summary>Asked for off the UI thread.</summary>
    static IReadOnlyList<string> SearchFolders() =>
    [
        .. new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos }
            .Select(Environment.GetFolderPath),
        UserFolders.DownloadsAsync().GetAwaiter().GetResult() ?? "",
    ];

    void Run(SearchResult r)
    {
        if (r.Id is { } id)
        {
            var history = LoadSearchHistory();
            history.Use(id);
            SafeFile.Write(SearchPath, history);
        }
        switch (r.Kind)
        {
            case SearchKind.Note:
                _dash.ShowPage(DashPage.Notes);
                _dash.NotesView.Open((Note)r.Item!);
                break;
            case SearchKind.Action when r.Value.StartsWith(Shortcuts.PagePrefix, StringComparison.Ordinal) || r.Value == "capture":
                Run(r.Value);
                break;
            case SearchKind.Action:
                Show(Face.Compact);
                if (r.Value == "settings")
                {
                    OpenSettings();
                }
                else
                {
                    Run(r.Value);
                }
                break;
            case SearchKind.App or SearchKind.File or SearchKind.Web:
                Show(Face.Compact);
                if (r.Kind == SearchKind.App)
                {
                    InstalledApps.Start(r.Value);
                }
                else
                {
                    Command.OpenDefault(r.Value);
                }
                break;
            case SearchKind.Clip:
                CopyAgain((ClipboardItem)r.Item!);
                break;
            case SearchKind.Answer:
                CopyAnswer(r.Value);
                break;
            case SearchKind.Timer:
                ChangeFocus(now =>
                {
                    _focus.SetMode(FocusMode.Timer, r.Length);
                    _focus.Start(now);
                });
                Done(Icons.Timer, $"Timer started · {r.Detail}");
                break;
            case SearchKind.Reminder:
                if (_dash.NotesView.AddReminder(r.Value))
                {
                    Done(Icons.Bell, $"Reminder set · {r.Detail}");
                }
                else
                {
                    Done(Icons.Warning, NotesFile.Full);
                }
                break;
            case SearchKind.NewNote:
                if (_dash.NotesView.NewNote(r.Value))
                {
                    Done(Icons.Pencil, "Note saved");
                }
                else
                {
                    Done(Icons.Warning, NotesFile.Full);
                }
                break;
        }
    }

    void Done(string icon, string text)
    {
        Show(Face.Compact);
        Say(icon, text);
    }

    async void CopyAnswer(string text)
    {
        Show(Face.Compact);
        if (Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            Say(Icons.Clipboard, "Copied", seconds: 1.2);
        }
    }
}
