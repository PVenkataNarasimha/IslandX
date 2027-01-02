using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// The island: hangs from the top of the screen (below the desktop's own bar). Hover shows a small panel, a click
/// opens the dashboard. The window keeps one size, bigger than the open island; only the pill inside it grows.
/// This part holds what happens; IslandWindow.Faces.cs how it looks and moves, IslandWindow.Daily.cs reminders,
/// breaks, water and weather, IslandWindow.Alerts.cs the PC's devices, network and new files,
/// IslandWindow.Live.cs calls, meetings and shortcuts, IslandWindow.Copies.cs the clipboard and notifications,
/// IslandWindow.Tray.cs the icon in the top bar and hiding, IslandWindow.Search.cs what Search looks through and does.
/// </summary>
sealed partial class IslandWindow : Window
{
    readonly SettingsStore _store = new(Path.Combine(SettingsStore.DefaultDirectory, "settings.json"));
    readonly NotesStore _notes = new();
    readonly MediaPlayers _players = new();
    readonly VolumeControl _volume = new("sink");
    readonly FocusTimer _focus = new();
    readonly DispatcherTimer _hoverTimer, _leaveTimer, _messageTimer, _clock;
    readonly DispatcherTimer _second = new() { Interval = TimeSpan.FromSeconds(1) };

    IslandSettings _s;
    BatteryState _battery = BatteryState.None;
    string? _song;
    bool _wasActive;
    SettingsWindow? _settingsWindow;
    readonly bool _firstStart;

    public IslandWindow()
    {
        var loaded = _store.Load();
        if (loaded.Error is { } error)
        {
            SafeFile.PutAside(_store.FilePath, error);
        }
        _s = loaded.Settings;
        _firstStart = !loaded.FileExists;
        if (_firstStart)
        {
            SaveSettings(); // A file to edit, and the tour isn't shown again.
        }
        if (ThemePresets.ForMode(_s, SystemTheme.IsLight()) is { } now)
        {
            _s.Theme = now; // The style changed while IslandX was closed.
        }

        Title = "IslandX";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Width = Dashboard.DashWidth + 2 * CatchMargin;
        Height = Dashboard.DashHeight + CatchMargin;
        NativeWindow.Prepare(this);
        Content = new Panel { Background = Brushes.Transparent, Children = { _pill } }; // Transparent, not null: it takes the mouse.

        _hoverTimer = Once(() => Show(Face.Preview));
        _leaveTimer = Once(() => Show(Face.Compact));
        _messageTimer = Once(() =>
        {
            if (_face == Face.Message)
            {
                Show(Face.Compact);
                ShowReminderIfDue(); // Another may be waiting behind this one.
            }
        });
        _clock = Once(OnMinute);
        _second.Tick += (_, _) => OnSecond();

        _players.FromBrowsers = _s.MusicFromBrowsers;
        _focus.Rounds = _s.FocusRounds;
        _focus.AutoStartNext = _s.FocusAutoStart;
        _focus.SetMode(FocusMode.Pomodoro, FocusLength(FocusMode.Pomodoro));

        AddPointer();
        AddFileDrop();
        var reset = MenuItem("Reset position", ResetPlace);
        _pill.ContextMenu = new ContextMenu { Items = { MenuItem("Open", OpenDashboard), MenuItem("Settings", OpenSettings), reset, new Separator(), MenuItem("Quit IslandX", Close) } };
        // With the keyboard the arrows work in the menu, and a click elsewhere closes it.
        _pill.ContextMenu.Opening += (_, _) => reset.IsVisible = _s.IsMoved;
        _pill.ContextMenu.Opened += (_, _) => _native.TakeKeyboard();
        _pill.ContextMenu.Closed += (_, _) => LeaveKeyboard();
        Build();
        Place();

        _players.Changed += OnMusic;
        _volume.Changed += OnVolume;
        _volume.RecordersChanged += ReadRecorders;
        Opened += (_, _) =>
        {
            _native.Open(this);
            Place();
            TakeMouse();
            Screens.Changed += (_, _) => Place();
            _ = _players.StartAsync();
            _volume.Start();
            SystemTheme.Watch(() =>
            {
                if (ThemePresets.ForMode(_s, SystemTheme.IsLight()) is not null)
                {
                    ChangeSettings(_ => { }); // Applying switches the theme.
                }
            });
            StartDaily();
            if (_firstStart)
            {
                Start(Once(async () => GiveBackAfter(await WelcomeWindow.OpenAsync(_s))), 1500); // After the island has come in.
            }
            StartAlerts();
            StartScreenTime();
            ApplyPhoneLink();
            _machine.Microphone.Changed += _ => ShowLive();
            ApplyClipboard();
            ApplyNotifications();
            RefreshMeeting();
            StartUpdates();
            StartTray();
            StartMorning();
            SelectedText.Watch();
            _ = Remote.ListenAsync(Run, _stopListening.Token);
            DesktopShortcuts.Listen(Run);
            DispatcherTimer.RunOnce(Report, TimeSpan.FromSeconds(1));
        };
        // The dashboard takes the keyboard (for notes); using another window closes it.
        Activated += (_, _) =>
        {
            _wasActive = true;
            if (_pill.ContextMenu.IsOpen)
            {
                Ui.FocusSoon(_pill.ContextMenu); // It opened before the island had the keyboard.
            }
        };
        Deactivated += (_, _) =>
        {
            if (_wasActive && _face == Face.Dashboard)
            {
                Show(Face.Compact);
            }
            _wasActive = false;
        };
        // Before the focused button: Avalonia would move the keyboard to the next button with the arrows.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (_face == Face.Dashboard && _dash.PageKey(e.Key, e.KeyModifiers))
            {
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, (_, e) => e.Handled = _face == Face.Dashboard && _dash.TypeToSearch(e.Text), RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _face == Face.Dashboard)
            {
                Show(Face.Compact);
            }

        };
        Closed += (_, _) =>
        {
            _settingsWindow?.Close();
            _notes.Flush();
            StopDaily();
            StopScreenTime();
            StopPhoneLink();
            StopAlerts();
            StopCopies();
            _updates.Dispose();
            StopTray();
            _players.Dispose();
            _volume.Dispose();
            _native.Dispose();
        };
    }

    // Clock and battery

    void OnMinute()
    {
        Place(); // The desktop's bar may have appeared or moved since.
        var before = _battery;
        _battery = Os.Battery();
        ShowClock();
        ShowWater(); // A new day starts at zero.
        WatchFolders(); // The first screenshot makes its folder.
        RefreshMeeting();
        EnterLists();
        _updates.CheckIfDue(_s);
        if (_battery == before)
        {
            return;
        }
        ShowBattery();
        if (_s.ChargedActivity && _battery.ReachedCharge(before, _s.ChargedPercent))
        {
            Say(Icons.Bolt, $"Charged · {_battery.Percent}%", seconds: 5);
            return;
        }
        if (!_s.BatteryActivities || !_battery.HasBattery)
        {
            return;
        }
        int low = _battery.LowLevel(_s.BatteryLowPercent, _s.BatteryCriticalPercent);
        if (_battery.AcOnline != before.AcOnline)
        {
            bool fill = _battery.AcOnline && _s.ChargingAnimation;
            Say(_battery.AcOnline ? Icons.Bolt : Icons.Battery, $"{_battery.StatusText} · {_battery.Percent}%", fill ? 3 : 2.5, fill ? _battery.Percent / 100.0 : null);
            if (fill && _face == Face.Message && !Still)
            {
                _message.FillUp(_battery.Percent / 100.0);
            }
        }
        else if (low > before.LowLevel(_s.BatteryLowPercent, _s.BatteryCriticalPercent))
        {
            Say(Icons.Battery, $"Battery low · {_battery.Percent}%", seconds: 5);
        }
    }

    // Music and volume

    /// <summary>The track to show; null when music is off.</summary>
    Track? Music => _s.MusicEnabled ? _players.Current : null;

    void OnMusic()
    {
        string? song = Music is { } t ? t.Title + "\n" + t.Artist : null;
        bool another = song is not null && _song is not null && song != _song;
        _song = song;
        ShowMusic();
        if (_face == Face.Compact)
        {
            Move(); // Wider or narrower.
        }
        if (another && _s.MusicShowOnTrackChange && Music!.IsPlaying && _face is Face.Compact or Face.Message && !_mouseOver && _messageClick is null)
        {
            Show(Face.Preview);
            Start(_leaveTimer, 3000);
        }
    }

    void OnVolume(bool external)
    {
        _dash.SetVolume(_volume.Level, _volume.Muted);
        if (external && _s.VolumeActivity && _volume.Level is { } level)
        {
            bool muted = _volume.Muted;
            Say(muted ? Icons.Muted : Icons.Speaker, muted ? "Muted" : $"{level}%", 1.8, muted ? 0 : level / 100.0);
        }
    }

    // Focus timer

    TimeSpan FocusLength(FocusMode mode) => TimeSpan.FromMinutes(mode == FocusMode.Timer ? _s.TimerMinutes : _s.FocusMinutes);

    void ChangeFocus(Action<DateTimeOffset> change)
    {
        change(DateTimeOffset.Now);
        if (!_focus.HasStarted)
        {
            _guard.Reset(); // Reset, or another mode: a new round counts from zero.
        }
        ShowFocus();
    }

    void ToggleFocus(DateTimeOffset now)
    {
        if (_focus.IsRunning)
        {
            _focus.Pause(now);
        }
        else
        {
            _focus.Start(now);
        }
    }

    void FinishFocus(DateTimeOffset now) => _focus.Finish(now, FocusLength(FocusMode.Pomodoro), TimeSpan.FromMinutes(_s.BreakMinutes));

    void OnSecond()
    {
        if (_focus.IsRunning)
        {
            var now = DateTimeOffset.Now;
            if (_focus.IsDone(now))
            {
                string? how = Focusing ? EndFocusRound() : null;
                FinishFocus(now);
                DesktopSettings.Ding();
                string next = _focus.Mode == FocusMode.Timer ? "Time's up" : _focus.OnBreak ? $"Break · {_s.BreakMinutes} min" : $"Focus · {_s.FocusMinutes} min";
                Say(Icons.Timer, how is null ? next : $"{next} · {how}", seconds: 6);
            }
            ShowFocus();
        }
        if (_calls.Any)
        {
            ShowLive();
        }
        TickMusic();
        if (IsMeasuring)
        {
            _dash.SystemView.Tick();
        }
    }

    bool IsOpen(DashPage page) => _face == Face.Dashboard && _dash.Page == page;

    bool IsMeasuring => IsOpen(DashPage.System);

    /// <summary>Runs only while something on the island changes every second.</summary>
    void UpdateSecondTimer() =>
        _second.IsEnabled = _focus.IsRunning || IsMeasuring || _calls.Any || (_face is Face.Preview or Face.Dashboard && Music?.IsPlaying == true);

    // Settings

    void OpenSettings()
    {
        Show(Face.Compact); // It would cover the window.
        if (_settingsWindow is not null)
        {
            _native.ToFront(_settingsWindow);
            return;
        }
        _settingsWindow = new SettingsWindow(_s, ApplySettings, _updates, FlashMessage, EnableFrontApp, ClearScreenTime, StartPairing, ForgetPhone, PickFilesForPhone);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        GiveBackAfter(_settingsWindow);
        _settingsWindow.ShowPhones(_phones.Phones, _link is null ? [] : Addresses());
        _settingsWindow.Show();
    }

    /// <summary>
    /// When the user closes this window, the app they were in before takes the keyboard again, unless the
    /// settings are open. macOS leaves IslandX in front otherwise, with nothing to type into.
    /// </summary>
    void GiveBackAfter(Window window)
    {
        bool wasActive = false;
        window.Closing += (_, _) => wasActive = window.IsActive;
        window.Closed += (_, _) =>
        {
            if (_face != Face.Dashboard)
            {
                Start(_tidy, 15_000);
            }
            if (wasActive && _settingsWindow is null)
            {
                _native.ReleaseKeyboard();
            }
        };
    }

    /// <summary>A setting changed on the island itself; an open settings window takes it over.</summary>
    void ChangeSettings(Action<IslandSettings> change)
    {
        var s = IslandJson.Clone(_s);
        change(s);
        ApplySettings(s);
        _settingsWindow?.TakeOver(_s);
    }

    void ApplySettings(IslandSettings settings)
    {
        var theme = ThemePresets.ForMode(settings, SystemTheme.IsLight());
        if (theme is not null)
        {
            // Following the system was just turned on, or the theme for the current style was changed.
            settings = IslandJson.Clone(settings);
            settings.Theme = theme;
        }
        bool calendar = (settings.CalendarEnabled, settings.CalendarReminderMinutes) != (_s.CalendarEnabled, _s.CalendarReminderMinutes);
        bool length = settings.FocusMinutes != _s.FocusMinutes || settings.TimerMinutes != _s.TimerMinutes;
        _s = IslandJson.Clone(settings).Normalize();
        SaveSettings();
        if (length && !_focus.HasStarted)
        {
            _focus.SetMode(_focus.Mode, FocusLength(_focus.Mode));
        }
        if (_players.FromBrowsers != _s.MusicFromBrowsers)
        {
            _players.FromBrowsers = _s.MusicFromBrowsers;
            _players.Refresh();
        }
        if (!_s.CallTimer)
        {
            _calls.Clear();
            _recording = null;
        }
        else if (_recording is null)
        {
            ReadRecorders();
        }
        if (calendar)
        {
            _upcomingAt = default;
        }
        Build();
        ApplyClipboard();
        ApplyNotifications();
        RefreshCalendar();
        RefreshMeeting();
        UpdateWatch();
        WatchFolders();
        WatchCameras();
        WatchLockKeys();
        ApplyScreenTime();
        ApplyPhoneLink();
        RefreshWeather();
        UpdatePresence();
        Place();
        if (theme is not null)
        {
            _settingsWindow?.TakeOver(_s);
        }
    }

    /// <summary>One line for whoever starts it from a terminal: where the desktop really put the window.</summary>
    void Report()
    {
        var screen = Screens.Primary;
        Console.WriteLine($"IslandX: desktop {Os.Desktop}, screen {screen?.Bounds}, work area {screen?.WorkingArea},"
            + $" scale {screen?.Scaling}, window at {Position}, see-through: {ActualTransparencyLevel}");
    }

    static MenuItem MenuItem(string text, Action action)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => action();
        return item;
    }

    void SaveSettings()
    {
        try
        {
            _store.Save(_s);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"IslandX: settings not saved ({e.Message}).");
        }
    }

    static void Start(DispatcherTimer timer, double milliseconds)
    {
        timer.Stop();
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds));
        timer.Start();
    }

    static DispatcherTimer Once(Action action)
    {
        var timer = new DispatcherTimer();
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        return timer;
    }
}
