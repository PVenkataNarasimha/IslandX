using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

enum DashPage { Home, Focus, Notes }

/// <summary>What opens when the island is clicked: Home (clock, music, volume), Focus and Notes.</summary>
sealed class Dashboard : UserControl
{
    public const double DashWidth = 600, DashHeight = 340;

    readonly Ui _ui;
    readonly IslandSettings _s;
    readonly NotesStore _notes;
    readonly Dictionary<DashPage, (Button Tab, Control View)> _pages = [];
    readonly TextBlock _time, _date, _greeting, _battery, _volumeText;
    readonly MusicCard _music;
    readonly LevelBar _volume;
    readonly Button _mute;
    readonly Control _volumeRow;

    readonly TextBlock _focusTime, _focusStatus;
    readonly Button _focusPlay, _focusSkip, _focusMore;
    readonly Dictionary<FocusMode, Button> _modes = [];

    readonly StackPanel _noteList = new() { Spacing = 4 };
    readonly TextBox _editor;
    readonly Button _delete;
    Note? _note;
    bool _loading;

    public DashPage Page { get; private set; }

    public event Action? CloseClicked, SettingsClicked, FocusToggled, FocusReset, FocusSkipped;
    public event Action<int>? FocusMore;
    public event Action<FocusMode>? FocusModePicked;

    public Dashboard(Ui ui, IslandSettings s, MediaPlayers players, VolumeControl volume, NotesStore notes)
    {
        (_ui, _s, _notes) = (ui, s, notes);
        Width = DashWidth;
        Height = DashHeight;

        // Home
        _greeting = ui.Label(13, ui.Accent);
        _time = ui.Label(40, ui.Text, FontWeight.SemiBold);
        _date = ui.Label(13, ui.Secondary);
        _music = new MusicCard(ui, players, 84);
        _mute = ui.IconButton(Icons.Speaker, "Mute", volume.ToggleMute, 32);
        _volume = new LevelBar { Fill = ui.Text, Track = ui.Hover, Margin = new Thickness(12, 0) };
        _volume.Picked += v => volume.Set((int)Math.Round(v * 100));
        AutomationProperties.SetName(_volume, "Volume");
        _volumeText = ui.Label(12, ui.Secondary);
        _volumeText.Width = 38;
        _volumeText.TextAlignment = TextAlignment.Right;
        _volumeRow = ui.Card(Row(_mute, _volumeText, _volume));
        ((Border)_volumeRow).Padding = new Thickness(12, 8);
        var clock = ui.Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _greeting, _time, _date } });
        var home = new Grid { ColumnDefinitions = new("200,12,*"), RowDefinitions = new("*,Auto"), Children = { clock } };
        var music = ui.Card(_music);
        Grid.SetColumn(music, 2);
        home.Children.Add(music);
        _volumeRow.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(_volumeRow, 1);
        Grid.SetColumnSpan(_volumeRow, 3);
        home.Children.Add(_volumeRow);

        // Focus
        _focusTime = ui.Label(64, ui.Text, FontWeight.SemiBold);
        _focusStatus = ui.Label(14, ui.Secondary);
        _focusTime.HorizontalAlignment = _focusStatus.HorizontalAlignment = HorizontalAlignment.Center;
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var mode in Enum.GetValues<FocusMode>())
        {
            var b = ui.TextButton(mode.ToString(), () => FocusModePicked?.Invoke(mode));
            _modes[mode] = b;
            modes.Children.Add(b);
        }
        _focusPlay = ui.IconButton(Icons.Play, "Start", () => FocusToggled?.Invoke(), 48, filled: true);
        _focusSkip = ui.TextButton("Skip", () => FocusSkipped?.Invoke());
        _focusMore = ui.TextButton("+5 min", () => FocusMore?.Invoke(5));
        var focus = ui.Card(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 10,
            Children =
            {
                modes, _focusTime, _focusStatus,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { ui.IconButton(Icons.Reset, "Reset", () => FocusReset?.Invoke(), 38), _focusPlay, _focusMore, _focusSkip },
                },
            },
        });

        // Notes
        _editor = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxLength = NotesFile.MaxLength,
            PlaceholderText = "Write something",
            Background = Brushes.Transparent,
            Foreground = ui.Text,
            CaretBrush = ui.Text,
            BorderThickness = default,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontSize = 14,
        };
        foreach (string state in new[] { "PointerOver", "Focused" })
        {
            _editor.Resources["TextControlBackground" + state] = Brushes.Transparent;
            _editor.Resources["TextControlForeground" + state] = ui.Text;
            _editor.Resources["TextControlBorderThemeThickness" + state] = default(Thickness);
            _editor.Resources["TextControlBorderBrush" + state] = Brushes.Transparent;
        }
        AutomationProperties.SetName(_editor, "Note");
        _editor.TextChanged += (_, _) => Edited();
        _delete = ui.TextButton("Delete", DeleteNote);
        _delete.HorizontalAlignment = HorizontalAlignment.Right;
        _delete.LostFocus += (_, _) => Arm(false);
        var add = ui.TextButton("New note", NewNote);
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        var list = new DockPanel { Children = { add, new ScrollViewer { Content = _noteList, Margin = new Thickness(0, 8, 0, 0) } } };
        DockPanel.SetDock(add, Dock.Top);
        var paper = new DockPanel { Children = { _delete, _editor } };
        DockPanel.SetDock(_delete, Dock.Bottom);
        var notesPage = new Grid { ColumnDefinitions = new("180,12,*") };
        var left = ui.Card(list);
        left.Padding = new Thickness(10);
        var right = ui.Card(paper);
        right.Padding = new Thickness(8);
        Grid.SetColumn(right, 2);
        notesPage.Children.Add(left);
        notesPage.Children.Add(right);

        // Header
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (page, view) in new (DashPage, Control)[] { (DashPage.Home, home), (DashPage.Focus, focus), (DashPage.Notes, notesPage) })
        {
            var tab = ui.TextButton(page.ToString(), () => ShowPage(page));
            tabs.Children.Add(tab);
            _pages[page] = (tab, view);
        }
        _battery = ui.Label(12, ui.Secondary);
        var end = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                _battery,
                ui.IconButton(Icons.Sliders, "Settings", () => SettingsClicked?.Invoke(), 32),
                ui.IconButton(Icons.Close, "Close", () => CloseClicked?.Invoke(), 32),
            },
        };
        DockPanel.SetDock(end, Dock.Right);
        var header = new DockPanel { Height = 32, Margin = new Thickness(0, 0, 0, 12), LastChildFill = false, Children = { end, tabs } };
        DockPanel.SetDock(header, Dock.Top);
        var pages = new Panel();
        foreach (var (_, view) in _pages.Values)
        {
            pages.Children.Add(view);
        }
        Content = new DockPanel { Margin = new Thickness(20, 16, 20, 20), Children = { header, pages } };
        ShowPage(DashPage.Home);
        ListNotes(select: _notes.All.FirstOrDefault());
    }

    static DockPanel Row(Control left, Control right, Control fill)
    {
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        return new DockPanel { Children = { left, right, fill } };
    }

    static void Mark(Ui ui, Button b, bool on)
    {
        b.Background = on ? ui.Text : ui.Tile;
        foreach (string state in new[] { "PointerOver", "Pressed" })
        {
            b.Resources["ButtonBackground" + state] = on ? ui.Text : ui.Hover;
        }
        ((TextBlock)b.Content!).Foreground = on ? ui.Back : ui.Text;
    }

    public void ShowPage(DashPage page)
    {
        Page = page;
        foreach (var (p, (tab, view)) in _pages)
        {
            view.IsVisible = p == page;
            Mark(_ui, tab, p == page);
        }
        Arm(false);
        if (page == DashPage.Notes)
        {
            _editor.Focus();
        }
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

    public void SetMusic(Track? t, Avalonia.Media.Imaging.Bitmap? art, IBrush color) => _music.Show(t, art, color);

    public void TickMusic() => _music.Tick();

    public void SetVolume(int? level, bool muted)
    {
        _volumeRow.IsVisible = level is not null;
        _volume.Value = muted ? 0 : (level ?? 0) / 100.0;
        _volumeText.Text = muted ? "Muted" : $"{level}%";
        Ui.SetIcon(_mute, muted ? Icons.Muted : Icons.Speaker, muted ? "Unmute" : "Mute");
    }

    public void SetFocus(FocusTimer f, DateTimeOffset now)
    {
        _focusTime.Text = FocusTimer.Format(f.Shown(now));
        string state = f.IsRunning ? "" : f.HasStarted ? "Paused" : "Ready";
        _focusStatus.Text = f.Mode == FocusMode.Pomodoro
            ? string.Join(" · ", new[] { f.OnBreak ? "Break" : $"Focus {f.Round} of {f.Rounds}", state }.Where(x => x.Length > 0))
            : state.Length > 0 ? state : "Running";
        Ui.SetIcon(_focusPlay, f.IsRunning ? Icons.Pause : Icons.Play, f.IsRunning ? "Pause" : "Start");
        _focusSkip.IsVisible = f.Mode == FocusMode.Pomodoro;
        _focusMore.IsVisible = f.Mode != FocusMode.Stopwatch;
        foreach (var (mode, b) in _modes)
        {
            Mark(_ui, b, mode == f.Mode);
        }
    }

    // Notes

    void ListNotes(Note? select)
    {
        _note = select;
        _noteList.Children.Clear();
        foreach (var n in _notes.All)
        {
            var summary = NoteSummary.Of(n.Text);
            var b = _ui.TextButton(summary.Title, () => ListNotes(n));
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Background = n == select ? _ui.Hover : Brushes.Transparent;
            _noteList.Children.Add(b);
        }
        _loading = true;
        _editor.Text = select?.Text ?? "";
        _loading = false;
        _delete.IsVisible = select is not null;
        Arm(false);
    }

    void NewNote()
    {
        if (_note is { Text: "" } || _notes.Add() is not { } note)
        {
            _editor.Focus(); // An empty one is already there (or the list is full).
            return;
        }
        ListNotes(note);
        _editor.Focus();
    }

    void Edited()
    {
        string text = _editor.Text ?? "";
        if (_loading || (_note is null && text.Length == 0) || _note?.Text == text)
        {
            return;
        }
        bool isNew = _note is null;
        _note ??= _notes.Add(); // Typed without pressing New note first.
        if (_note is null)
        {
            return;
        }
        _notes.Edit(_note, text);
        if (isNew)
        {
            int caret = _editor.CaretIndex;
            ListNotes(_note);
            _editor.CaretIndex = caret;
        }
        else if (_notes.All.IndexOf(_note) is var i and >= 0 && i < _noteList.Children.Count && _noteList.Children[i] is Button { Content: TextBlock title } b)
        {
            title.Text = NoteSummary.Of(text).Title;
            AutomationProperties.SetName(b, title.Text);
        }
    }

    bool _armed;

    /// <summary>Delete asks once: the first press turns it into "Really delete?".</summary>
    void Arm(bool on)
    {
        _armed = on;
        ((TextBlock)_delete.Content!).Text = on ? "Really delete?" : "Delete";
    }

    void DeleteNote()
    {
        if (_note is null)
        {
            return;
        }
        if (!_armed && _note.Text.Length > 0)
        {
            Arm(true);
            return;
        }
        _notes.Remove(_note);
        ListNotes(_notes.All.FirstOrDefault());
    }
}
