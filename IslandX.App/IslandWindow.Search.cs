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
    static string AppsPath => Path.Combine(SettingsStore.DefaultDirectory, "apps.json");

    SearchSession? _search;

    void InitSearch()
    {
        var d = View.Dashboard;
        d.PageChanged += page => OpenSearch(page == DashPage.Search);
        d.SearchTyped += text => _search?.Type(text);
        d.SearchRun += Run;
        d.SearchEntered += () => _search?.Enter(Run);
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
            // Windows takes a second or more to list the apps. With the list of the last time, Enter opens one at once.
            SearchApp[] known = [.. (Load<SearchApp[]>(AppsPath) ?? []).Where(a => a is { Name.Length: > 0, Id.Length: > 0 })];
            _search = new(new(known, [.. own, .. actions], SortedNotes(), _clips.Items.ToList()), () => ReadApps(known), SearchFolders, LoadSearchHistory());
            _search.Found += View.Dashboard.SetSearch;
            _search.Start();
        }
    }

    /// <summary>The apps as they are now, kept for the next time. Off the UI thread.</summary>
    IReadOnlyList<SearchApp> ReadApps(SearchApp[] known)
    {
        var apps = InstalledApps.Read();
        if (!apps.SequenceEqual(known))
        {
            Dispatcher.BeginInvoke(() => Save(AppsPath, apps));
        }
        return apps;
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
                // What opens takes the keyboard. Until then it stays here: given back at once, what opened stayed behind the app before now and then.
                Collapse(restoreFocus: false);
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
        bool kept = true;
        if (r.Kind == SearchKind.Reminder)
        {
            kept = AddReminderLine(r.Value);
        }
        else if (r.Kind == SearchKind.NewNote)
        {
            kept = NewNote(r.Value) is not null;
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
            case SearchKind.Reminder when kept: SaySearch("Reminder set", r.Detail, "\uE823"); break;
            case SearchKind.NewNote when kept: SaySearch("Note saved", "", "\uE70B"); break;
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

    /// <summary>Off the UI thread: the island is closing, and what opens can take a moment.</summary>
    async void OpenFound(SearchResult r)
    {
        try
        {
            await Task.Run(() =>
            {
                if (r.Kind == SearchKind.App)
                {
                    InstalledApps.Start(r.Value);
                }
                else
                {
                    InstalledApps.Open(r.Value);
                }
            });
        }
        catch (Win32Exception e)
        {
            LogMessage?.Invoke($"Opening a search result failed: {e.Message}");
        }
        await Task.Delay(3000);
        if (!_pinned)
        {
            RestoreForeground(); // Nothing came in front: back to the app before.
        }
    }
}
