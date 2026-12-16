using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;
using IslandX.Linux.Pages;
using IslandX.Linux.Services;

namespace IslandX.Linux;

enum DashPage { Home, Music, Focus, Notes, Weather, Units, System }

/// <summary>What opens when the island is clicked: a row of pages, with Home (clock, music, volume) first.</summary>
sealed class Dashboard : UserControl
{
    public const double DashWidth = 600, DashHeight = 340;

    readonly Ui _ui;
    readonly IslandSettings _s;
    readonly Dictionary<DashPage, (Button Tab, Control View)> _pages = [];
    readonly TextBlock _time, _date, _greeting, _battery, _volumeText, _weatherText;
    readonly ContentControl _weatherIcon = new();
    readonly StackPanel _weatherLine;
    readonly MusicCard _homeMusic, _music;
    readonly LevelBar _volume;
    readonly Button _mute;
    readonly Border _volumeRow;

    public FocusPage FocusView { get; }
    public NotesPage NotesView { get; }
    public WeatherPage WeatherView { get; }
    public SystemPage SystemView { get; }
    readonly UnitsPage _units;

    public DashPage Page { get; private set; }

    public event Action? CloseClicked, SettingsClicked, PageChanged;

    public Dashboard(Ui ui, IslandSettings s, MediaPlayers players, VolumeControl volume, NotesStore notes)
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
        _mute = ui.IconButton(Icons.Speaker, "Mute", volume.ToggleMute, 32);
        _volume = new LevelBar { Fill = ui.Text, Track = ui.Hover, Margin = new Thickness(12, 0) };
        _volume.Picked += v => volume.Set((int)Math.Round(v * 100));
        AutomationProperties.SetName(_volume, "Volume");
        _volumeText = ui.Label(12, ui.Secondary);
        _volumeText.Width = 38;
        _volumeText.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(_mute, Dock.Left);
        DockPanel.SetDock(_volumeText, Dock.Right);
        _volumeRow = ui.Card(new DockPanel { Children = { _mute, _volumeText, _volume } });
        _volumeRow.Padding = new Thickness(12, 8);
        _volumeRow.Margin = new Thickness(0, 12, 0, 0);
        var clock = ui.Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _greeting, _time, _date, _weatherLine, _battery } });
        var homeMusic = ui.Card(_homeMusic);
        Grid.SetColumn(homeMusic, 2);
        Grid.SetRow(_volumeRow, 1);
        Grid.SetColumnSpan(_volumeRow, 3);
        var home = new Grid { ColumnDefinitions = new("200,12,*"), RowDefinitions = new("*,Auto"), Children = { clock, homeMusic, _volumeRow } };

        _music = new MusicCard(ui, players, 190);
        FocusView = new FocusPage(ui);
        NotesView = new NotesPage(ui, notes);
        WeatherView = new WeatherPage(ui, s);
        _units = new UnitsPage(ui);
        SystemView = new SystemPage(ui);

        // Header
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var pages = new Panel();
        foreach (var (page, view) in new (DashPage, Control)[]
        {
            (DashPage.Home, home), (DashPage.Music, ui.Card(_music)), (DashPage.Focus, FocusView), (DashPage.Notes, NotesView),
            (DashPage.Weather, WeatherView), (DashPage.Units, _units), (DashPage.System, SystemView),
        })
        {
            var tab = ui.TextButton(page.ToString(), () => ShowPage(page));
            tab.Padding = new Thickness(10, 0);
            tabs.Children.Add(tab);
            pages.Children.Add(view);
            _pages[page] = (tab, view);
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

    public void ShowPage(DashPage page)
    {
        Page = page;
        foreach (var (p, (tab, view)) in _pages)
        {
            view.IsVisible = p == page;
            _ui.Mark(tab, p == page);
        }
        switch (page)
        {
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
        _volume.Value = muted ? 0 : (level ?? 0) / 100.0;
        _volumeText.Text = muted ? "Muted" : $"{level}%";
        Ui.SetIcon(_mute, muted ? Icons.Muted : Icons.Speaker, muted ? "Unmute" : "Mute");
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
