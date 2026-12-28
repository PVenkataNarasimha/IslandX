using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;
using IslandX.Linux.Pages;
using IslandX.Linux.Services;

namespace IslandX.Linux;

enum DashPage { Home, Controls, Music, Focus, ScreenTime, Notes, Calendar, Notifications, Clipboard, Weather, Units, System, Search }

/// <summary>What opens when the island is clicked: a row of pages, with Home (clock, music, volume) first.</summary>
sealed class Dashboard : UserControl
{
    public const double DashWidth = 680, DashHeight = 340;

    readonly Ui _ui;
    readonly IslandSettings _s;
    readonly Dictionary<DashPage, (Button Tab, string Icon, Control View)> _pages = [];
    readonly TextBlock _time, _date, _greeting, _battery, _weatherText;
    readonly ContentControl _weatherIcon = new();
    readonly StackPanel _weatherLine;
    readonly MusicCard _homeMusic, _music;
    readonly LevelRow _volume;
    readonly Border _volumeRow;

    public ControlsPage ControlsView { get; }
    public FocusPage FocusView { get; }
    public ScreenTimePage ScreenTimeView { get; }
    public NotesPage NotesView { get; }
    public CalendarPage CalendarView { get; }
    public NotificationsPage NotificationsView { get; }
    public ClipboardPage ClipboardView { get; }
    public WeatherPage WeatherView { get; }
    public SystemPage SystemView { get; }
    public SearchPage SearchView { get; }
    readonly UnitsPage _units;

    public DashPage Page { get; private set; }

    public event Action? CloseClicked, SettingsClicked, PageChanged;

    public Dashboard(Ui ui, IslandSettings s, MediaPlayers players, VolumeControl volume, NotesStore notes, Machine machine, Action<string> openSettings, Action<Action<IslandSettings>> change)
    {
        (_ui, _s) = (ui, s);
        Width = DashWidth;
        Height = DashHeight;

        // Home
        _greeting = ui.Label(13, ui.Accent);
        _time = ui.Label(36, ui.Text, FontWeight.SemiBold);
        _date = ui.Label(13, ui.Secondary);
        _weatherText = ui.Label(12, ui.Secondary);
        _weatherLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { _weatherIcon, _weatherText } };
        _battery = ui.Label(12, ui.Secondary);
        _homeMusic = new MusicCard(ui, players, 84);
        _volume = new LevelRow(ui, Icons.Speaker, "Volume", volume.Set, volume.ToggleMute, Icons.Muted);
        _volumeRow = ui.Card(_volume);
        _volumeRow.Padding = new Thickness(12, 8);
        _volumeRow.Margin = new Thickness(0, 12, 0, 0);
        var clock = ui.Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _greeting, _time, _date, _weatherLine, _battery } });
        var homeMusic = ui.Card(_homeMusic);
        Grid.SetColumn(homeMusic, 2);
        Grid.SetRow(_volumeRow, 1);
        Grid.SetColumnSpan(_volumeRow, 3);
        var home = new Grid { ColumnDefinitions = new("200,12,*"), RowDefinitions = new("*,Auto"), Children = { clock, homeMusic, _volumeRow } };

        _music = new MusicCard(ui, players, 190);
        ControlsView = new ControlsPage(ui, machine, openSettings);
        FocusView = new FocusPage(ui);
        ScreenTimeView = new ScreenTimePage(ui);
        NotesView = new NotesPage(ui, notes);
        CalendarView = new CalendarPage(ui, () => change(s => s.CalendarEnabled = true));
        NotificationsView = new NotificationsPage(ui, () => change(s => s.NotificationsEnabled = true));
        ClipboardView = new ClipboardPage(ui, () => change(s => s.ClipboardHistoryEnabled = true));
        WeatherView = new WeatherPage(ui, s);
        _units = new UnitsPage(ui);
        SystemView = new SystemPage(ui);
        SearchView = new SearchPage(ui);

        // Header
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        var pages = new Panel();
        foreach (var (page, icon, view) in new (DashPage, string, Control)[]
        {
            (DashPage.Home, Icons.Home, home), (DashPage.Controls, Icons.Toggle, ControlsView), (DashPage.Music, Icons.Note, ui.Card(_music)), (DashPage.Focus, Icons.Timer, FocusView), (DashPage.ScreenTime, Icons.Hourglass, ScreenTimeView),
            (DashPage.Notes, Icons.Pencil, NotesView), (DashPage.Calendar, Icons.Calendar, CalendarView), (DashPage.Notifications, Icons.Bell, NotificationsView),
            (DashPage.Clipboard, Icons.Clipboard, ClipboardView), (DashPage.Weather, Icons.SunCloud, WeatherView), (DashPage.Units, Icons.Swap, _units), (DashPage.System, Icons.Chart, SystemView), (DashPage.Search, Icons.Search, SearchView),
        })
        {
            if (page == DashPage.Notifications && !Os.ReadsNotifications)
            {
                continue;
            }
            var tab = ui.IconButton(icon, page.ToString(), () => ShowPage(page));
            tab.Height = 32;
            tab.CornerRadius = new CornerRadius(16);
            tabs.Children.Add(tab);
            pages.Children.Add(view);
            _pages[page] = (tab, icon, view);
        }
        var end = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { ui.IconButton(Icons.Sliders, "Settings", () => SettingsClicked?.Invoke(), 32), ui.IconButton(Icons.Close, "Close", () => CloseClicked?.Invoke(), 32) },
        };
        DockPanel.SetDock(end, Dock.Right);
        var header = new DockPanel { Height = 32, Margin = new Thickness(0, 0, 0, 12), LastChildFill = false, Children = { end, tabs } };
        DockPanel.SetDock(header, Dock.Top);
        Content = new DockPanel { Margin = new Thickness(20, 16, 20, 20), Children = { header, pages } };
        ShowPage(DashPage.Home);
    }

    /// <summary>
    /// Moves between pages with the keyboard: Ctrl and 1 to 9 open the pages in order; the left and right arrows
    /// go one page along, unless a text box, slider or list has the keyboard. True when the key was used.
    /// </summary>
    public bool PageKey(Key key, KeyModifiers modifiers)
    {
        List<DashPage> shown = [.. _pages.Keys];
        DashPage to;
        if (modifiers == KeyModifiers.Control && key is >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9)
        {
            to = PageKeys.Number(shown, Page, key >= Key.NumPad1 ? key - Key.NumPad0 : key - Key.D0);
        }
        else if (modifiers == KeyModifiers.None && key is Key.Left or Key.Right
                 && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not (TextBox or Slider or ComboBox or ListBox or LevelBar))
        {
            to = PageKeys.Move(shown, Page, key == Key.Right ? 1 : -1);
        }
        else
        {
            return false;
        }
        if (to != Page)
        {
            ShowPage(to);
            _pages[to].Tab.Focus(); // Tab then goes on from the page's own place in the row.
        }
        return true;
    }

    /// <summary>A letter or digit typed where nothing else takes it: the search starts with it. True when it was used.</summary>
    public bool TypeToSearch(string? text)
    {
        if (text is not { Length: > 0 } || !char.IsLetterOrDigit(text[0]) || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox or ComboBox)
        {
            return false;
        }
        if (Page == DashPage.Search)
        {
            text = SearchView.Text + text; // Just opened: the box doesn't have the keyboard yet.
        }
        else
        {
            ShowPage(DashPage.Search);
        }
        SearchView.Enter(text);
        return true;
    }

    public void ShowPage(DashPage page)
    {
        Page = page;
        foreach (var (p, (tab, icon, view)) in _pages)
        {
            // Only the open page's tab has its name on it: there is no room for all of them.
            bool open = p == page;
            view.IsVisible = open;
            _ui.Fill(tab, open);
            Control shown = Ui.Icon(icon, open ? _ui.Back : _ui.Text, 15);
            if (open)
            {
                var name = _ui.Label(13, _ui.Back, FontWeight.Medium);
                name.Text = p == DashPage.ScreenTime ? "Screen time" : p.ToString();
                shown = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Margin = new Thickness(12, 0), Children = { shown, name } };
            }
            tab.Content = shown;
            tab.Width = open ? double.NaN : 31; // All of them and the longest name just fit.
        }
        switch (page)
        {
            case DashPage.Controls: ControlsView.Enter(); break;
            case DashPage.Notes: NotesView.Enter(); break;
            case DashPage.Weather: WeatherView.Enter(); break;
            case DashPage.Units: _units.Enter(); break;
            case DashPage.System: SystemView.Enter(); break;
        }
        PageChanged?.Invoke();
    }

    public void SetClock(DateTime now)
    {
        _time.Text = Clock.Time(now, _s.ClockFormat, CultureInfo.CurrentCulture);
        _date.Text = now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        _greeting.Text = IslandText.Greeting(now.Hour, _s.GreetingName);
    }

    public void SetBattery(BatteryState b)
    {
        _battery.IsVisible = b.HasBattery;
        _battery.Text = $"{b.Percent}% · {b.StatusText}";
    }

    public void SetMusic(Track? t, Avalonia.Media.Imaging.Bitmap? art, IBrush color)
    {
        _homeMusic.Show(t, art, color);
        _music.Show(t, art, color);
    }

    public void TickMusic()
    {
        _homeMusic.Tick();
        _music.Tick();
    }

    public void SetVolume(int? level, bool muted)
    {
        _volumeRow.IsVisible = level is not null;
        _volume.Show(level, muted);
    }

    public void SetWeather(WeatherNow? w, string? error)
    {
        WeatherView.Show(w, error);
        _weatherLine.IsVisible = w is not null;
        if (w is not null)
        {
            _weatherIcon.Content = Ui.Icon(WeatherPage.Icon(w.Kind, w.IsDay), _ui.Secondary, 15);
            _weatherText.Text = $"{Math.Round(w.Temperature)}° {w.Description}";
        }
    }
}
