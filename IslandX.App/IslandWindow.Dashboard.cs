using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;
using Microsoft.Win32;

namespace IslandX.App;

/// <summary>
/// The dashboard a click opens, and the modules behind it: focus timer,
/// screen time, clipboard history, notes and weather. Nothing here polls:
/// screen time follows foreground changes, the clipboard Windows'
/// WM_CLIPBOARDUPDATE, the focus timer one timer set for its end; the 1 s
/// display timer runs only while the dashboard is open.
/// </summary>
public partial class IslandWindow
{
    readonly Spring _dash = new();
    readonly DispatcherTimer _dashTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _focusEndTimer = new();
    readonly DispatcherTimer _focusTickTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _focusWasShown;
    readonly DispatcherTimer _notesSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    readonly FocusTimer _focus = new();
    readonly FocusGuard _guard = new();
    readonly ClipboardHistory _clips = new();
    readonly Dictionary<string, string> _appNames = [];
    readonly Dictionary<string, ImageSource?> _appIcons = [];

    bool _dashboard, _clipListening, _locked;
    int _dashTicks;
    NotesFile _notes = new();
    Note? _captureNote; // The note the capture shortcut opened, until the dashboard closes.
    ScreenTimeDay _screen = new();
    (string Key, string Name, string Path)? _screenApp;
    DateTime _screenSince, _screenSaved;
    WeatherService? _weatherService;
    WeatherNow? _weather;
    string? _weatherError, _weatherCity;
    bool _weatherLoading;

    /// <summary>The dashboard's settings button.</summary>
    public event Action? SettingsRequested;

    /// <summary>A change made from the dashboard (e.g. "turn clipboard history on") for the app to apply and save.</summary>
    public event Action<Action<IslandSettings>>? SettingsEdit;

    static string NotesPath => Path.Combine(SettingsStore.DefaultDirectory, "notes.json");
    static string ScreenTimePath => Path.Combine(SettingsStore.DefaultDirectory, "screentime.json");
    static string ClipPinsPath => Path.Combine(SettingsStore.DefaultDirectory, "clipboard-pins.json");

    void InitDashboard()
    {
        _notes = Load<NotesFile>(NotesPath)?.Normalize() ?? new NotesFile();
        _clips.RestorePins(Load<ClipPinsFile>(ClipPinsPath)); // Dropped again below if history is off.
        InitNoteReminders();
        _screen = Load<ScreenTimeDay>(ScreenTimePath) is { } day && day.Date == DateOnly.FromDateTime(DateTime.Now) ? day : new ScreenTimeDay();
        _screen.Apps ??= [];
        LoadWeek();

        _dashTimer.Tick += (_, _) =>
        {
            var now = DateTimeOffset.Now;
            View.Dashboard.SetFocus(_focus, now);
            View.Dashboard.SetMusicProgress(now);
            if (++_dashTicks % 15 == 0)
            {
                RefreshDashboard(); // Screen time, ages ("4m ago") and the date move slowly.
            }
        };
        _focusEndTimer.Tick += (_, _) => OnFocusEnd();
        _focusTickTimer.Tick += (_, _) => UpdateCompactFocus();
        _notesSaveTimer.Tick += (_, _) =>
        {
            SaveNotes();
            if (_dashboard)
            {
                View.Dashboard.SetNotes(SortedNotes(), null, DateTimeOffset.Now);
            }
        };

        InitSearch();
        var d = View.Dashboard;
        d.PageChanged += page =>
        {
            if (page == DashPage.Notifications)
            {
                _history.MarkRead();
                UpdateUnreadDot();
            }
            RefreshDashboard();
            RefreshStats();
        };
        d.CloseRequested += () => Collapse(restoreFocus: true);
        d.SettingsRequested += () =>
        {
            Collapse(restoreFocus: false);
            SettingsRequested?.Invoke();
        };
        d.MediaPlayPause += () => _ = _media.TogglePlayPauseAsync();

        d.FocusPlayPause += ToggleFocus;
        View.FocusPauseButton.Click += (_, _) => ToggleFocus(); // The pause button on the closed island.
        d.FocusReset += () =>
        {
            _focus.SetMode(_focus.Mode, FocusLength(_focus.Mode));
            ArmFocus();
        };
        d.FocusSkip += () =>
        {
            _focus.Finish(DateTimeOffset.Now, FocusLength(FocusMode.Pomodoro), TimeSpan.FromMinutes(_s.BreakMinutes));
            ArmFocus();
        };
        d.FocusModeChosen += mode =>
        {
            _focus.SetMode(mode, FocusLength(mode));
            ArmFocus();
        };

        d.NotificationsTurnOn += () => SettingsEdit?.Invoke(s => s.NotificationsEnabled = true);
        d.NotificationsQuietToggle += () => SettingsEdit?.Invoke(s => s.NotificationsQuiet = !s.NotificationsQuiet);
        d.NotificationMuteApp += MuteApp;
        d.NotificationsClear += () =>
        {
            _history.Clear();
            UpdateUnreadDot();
            RefreshNotificationsPage();
        };

        d.ClipboardTurnOn += () => SettingsEdit?.Invoke(s => s.ClipboardHistoryEnabled = true);
        d.ClipboardClear += () =>
        {
            _clips.ClearUnpinned(); // Like Windows' own history: pins stay until unpinned.
            ShowClipboardChange();
        };
        d.ClipboardDelete += item =>
        {
            _clips.Remove(item);
            if (item.Pinned)
            {
                SaveClipPins();
            }
            ShowClipboardChange();
        };
        d.ClipboardPin += item =>
        {
            if (item.Pinned ? _clips.Unpin(item) : _clips.Pin(item))
            {
                SaveClipPins();
            }
            ShowClipboardChange();
        };
        d.ClipboardCopy += CopyFromHistory;

        d.NoteNew += () => NewNote();
        d.NoteEdited += (note, text) =>
        {
            note.Text = text.Length > NotesFile.MaxLength ? text[..NotesFile.MaxLength] : text;
            note.Updated = DateTimeOffset.Now;
            if (NoteReminder.Sync(note, DateTime.Now))
            {
                UpdateNoteReminderTimer();
            }
            ScheduleNotesSave();
        };
        d.NoteDelete += note =>
        {
            _notes.Notes.Remove(note);
            d.SetNotes(SortedNotes(), null, DateTimeOffset.Now);
            ScheduleNotesSave();
        };
        d.NoteReminderSnoozed += SnoozeNoteReminder;
        d.ReminderAdded += line => AddReminderLine(line);
        d.NotePinToggled += note =>
        {
            note.Pinned = !note.Pinned;
            d.SetNotes(SortedNotes(), note, DateTimeOffset.Now);
            ScheduleNotesSave();
        };

        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    /// <summary>Called from Apply: settings that affect the modules.</summary>
    void ApplyDashboard()
    {
        _focus.Rounds = _s.FocusRounds;
        _focus.AutoStartNext = _s.FocusAutoStart;
        if (!_focus.HasStarted)
        {
            _focus.SetMode(_focus.Mode, FocusLength(_focus.Mode)); // New lengths apply to the next run.
        }
        ApplyHome();
        UpdateClipboardListener();
        if (!_s.DashboardEnabled && _dashboard)
        {
            SetDashboard(false);
        }
        if (_s.WeatherCity != _weatherCity || (_weather is { } w && w.Fahrenheit != WeatherForecast.UseFahrenheit(_s.TemperatureUnit, System.Globalization.RegionInfo.CurrentRegion.IsMetric)))
        {
            _weather = null; // Another city or unit: don't show the old weather.
            _weatherError = null;
        }
        if (_dashboard)
        {
            FetchWeatherIfStale();
            RefreshDashboard();
        }
    }

    TimeSpan FocusLength(FocusMode mode) => TimeSpan.FromMinutes(mode == FocusMode.Timer ? _s.TimerMinutes : _s.FocusMinutes);

    // Showing and hiding

    void SetDashboard(bool on)
    {
        if (_dashboard == on)
        {
            return;
        }
        _dashboard = on;
        View.DashboardOpen = on;
        if (on)
        {
            Memory.Keep();
            // Unread notifications (the dot on the closed island) open their page.
            View.Dashboard.ShowPage(_history.Unread > 0 ? DashPage.Notifications : DashPage.Home);
            RefreshDashboard();
            FetchWeatherIfStale();
            _dashTimer.Start();
        }
        else
        {
            Memory.GiveBackSoon();
            _dashTimer.Stop();
            View.Dashboard.EndEditing();
            OpenSearch(false);
            View.Dashboard.EnterSearch(false);
            DropEmptyCapture();
            if (_notesSaveTimer.IsEnabled)
            {
                SaveNotes();
            }
        }
        RefreshStats();
        UpdateTargets();
        Animate();
    }

    /// <summary>Once the dashboard has closed and the springs rest, the window shrinks back.</summary>
    void RefreshDashboard()
    {
        if (!_dashboard)
        {
            return;
        }
        var now = DateTimeOffset.Now;
        var d = View.Dashboard;
        d.SetDate(DateTime.Now);
        d.SetBattery(_battery, View.BatteryFill(_battery, LowLevel(_battery)));
        FlushScreenTime();
        d.SetScreenTime(_screen, DateTime.Now, _s.ScreenTimeEnabled, AppIcon);
        d.SetScreenWeek(_week.Last7(DateOnly.FromDateTime(DateTime.Now)), DateOnly.FromDateTime(DateTime.Now), _s.ScreenTimeLimitMinutes);
        d.SetWeather(_s.WeatherEnabled, _weather, _weatherError, now);
        d.SetWeatherPage(_s.WeatherEnabled ? _weather : null, _s.WeatherEnabled ? _weatherError : "Weather is off: press Enter in the city box to turn it on", _s.WeatherCity, _s.TemperatureUnit);
        RefreshCalendar(now);
        RefreshDashboardMusic();
        d.SetFocus(_focus, now);
        d.SetClipboard(_clips.Items, _clips.CanPin, _s.ClipboardHistoryEnabled, now);
        d.SetNotes(SortedNotes(), null, now);
        RefreshNotificationsPage();
    }

    void RefreshDashboardMusic()
    {
        View.Dashboard.SetMusicAvailable(MusicShown);
        if (_dashboard)
        {
            View.Dashboard.SetNowPlaying(MusicShown ? _music : null, MusicShown ? _art : null);
        }
    }

    // Focus timer: one timer armed for the end, nothing ticking in between.

    void ArmFocus()
    {
        _focusEndTimer.Stop();
        var now = DateTimeOffset.Now;
        if (!_focus.HasStarted)
        {
            _guard.Reset(); // Reset, or another mode: a new round counts from zero.
        }
        if (_focus.Remaining(now) is { } left)
        {
            _focusEndTimer.Interval = left + TimeSpan.FromMilliseconds(30);
            _focusEndTimer.Start();
        }
        if (_dashboard)
        {
            View.Dashboard.SetFocus(_focus, now);
        }
        UpdateCompactFocus();
    }

    /// <summary>A running or paused focus timer shows on the closed island, unless music is playing.</summary>
    bool FocusShown => _s.FocusOnIsland && _focus.HasStarted && !(MusicShown && _music!.IsPlaying);

    void ToggleFocus()
    {
        var now = DateTimeOffset.Now;
        if (_focus.IsRunning)
        {
            _focus.Pause(now);
        }
        else
        {
            _focus.Start(now);
        }
        ArmFocus();
    }

    void UpdateCompactFocus()
    {
        bool shown = FocusShown;
        View.SetCompactFocus(shown ? FocusTimer.Format(_focus.Shown(DateTimeOffset.Now)) : null, _focus.OnBreak, _focus.IsRunning);
        if (shown && _focus.IsRunning && IsVisible && !_isExpanded)
        {
            _focusTickTimer.Start(); // Only while the countdown is on screen.
        }
        else
        {
            _focusTickTimer.Stop();
        }
        if (shown != _focusWasShown)
        {
            _focusWasShown = shown;
            UpdateTargets(); // The compact island widens or narrows.
            Animate();
        }
    }

    void OnFocusEnd()
    {
        _focusEndTimer.Stop();
        var now = DateTimeOffset.Now;
        if (!_focus.IsDone(now))
        {
            ArmFocus(); // Woke a little early.
            return;
        }
        bool pomodoro = _focus.Mode == FocusMode.Pomodoro;
        bool roundDone = pomodoro && !_focus.OnBreak;
        string title = !pomodoro ? "Timer done" : _focus.OnBreak ? "Break over" : "Focus session done";
        string next = pomodoro ? (_focus.OnBreak ? $"Focus {_s.FocusMinutes} min" : $"Break {_s.BreakMinutes} min") : "";
        if (roundDone && _s.DistractingApps.Count > 0)
        {
            next = FocusGuard.Summary(_guard.Distractions); // How the round went, when apps are being watched.
        }
        _guard.Reset();
        if (roundDone)
        {
            LogFocusRound(_focus.Length); // For the daily summary.
        }
        _focus.Finish(now, FocusLength(FocusMode.Pomodoro), TimeSpan.FromMinutes(_s.BreakMinutes));
        ArmFocus();
        System.Media.SystemSounds.Asterisk.Play();
        PushActivity(new IslandActivity
        {
            Kind = "focus",
            Priority = 3,
            Title = title,
            Value = next,
            Glyph = "",
            Tone = ActivityTone.Good,
            Duration = TimeSpan.FromSeconds(6),
        });
    }

    /// <summary>A Pomodoro focus round is running (not a break, not paused).</summary>
    bool Focusing => _focus.Mode == FocusMode.Pomodoro && !_focus.OnBreak && _focus.IsRunning;

    /// <summary>A window came to the front: during a focus round, a distracting app gets a nudge.</summary>
    void CheckDistraction(IntPtr fg)
    {
        if ((_s.DistractingApps.Count == 0 && _siteNow is null) || !Focusing)
        {
            return;
        }
        var now = DateTimeOffset.Now;
        bool distracting = _siteNow is not null || _s.DistractingApps.Contains(ForegroundWatcher.ProcessName(fg));
        if (_guard.OnDistraction(distracting, focusing: true, now))
        {
            PushActivity(new IslandActivity
            {
                Kind = "distraction",
                Priority = 3,
                Title = "Back to focus?",
                Value = $"{FocusTimer.Format(_focus.Shown(now))} left",
                Glyph = "",
                Tone = ActivityTone.Bad,
                Duration = TimeSpan.FromSeconds(4),
                DismissOnOpen = true,
            });
        }
    }

    // Screen time: the app in front, counted between foreground changes.

    /// <summary>A new window came to the front (or the session was unlocked): close the old span, start a new one.</summary>
    void TrackForeground(IntPtr fg)
    {
        FlushScreenTime();
        TrackSite(fg); // Its nudge, if any, follows from OnForegroundChanged, with the app's.
        _screenApp = null;
        if (!_s.ScreenTimeEnabled || _locked || fg == IntPtr.Zero || ForegroundWatcher.IsShellWindow(fg))
        {
            return;
        }
        // shortcut: Store apps all show as "Application Frame Host"; resolve their real app if users ask.
        string path = ForegroundWatcher.ProcessPath(fg);
        if (path.Length == 0)
        {
            return; // An elevated app: Windows hides its name.
        }
        string key = Path.GetFileName(path).ToLowerInvariant();
        _screenApp = (key, AppName(key, path), path);
        _screenSince = DateTime.Now;
        CheckAppLimit();
    }

    void FlushScreenTime()
    {
        var now = DateTime.Now;
        if (_screenApp is { } app)
        {
            _screen.Add(app.Key, app.Name, app.Path, _screenSince, now);
            _screenSince = now;
        }
        FlushSite(now);
        TrackWeek(save: false);
        if (now - _screenSaved > TimeSpan.FromMinutes(1))
        {
            SaveScreenTime(); // At most once a minute.
        }
    }

    void SaveScreenTime()
    {
        _screenSaved = DateTime.Now;
        if (_screen.Apps.Count > 0 || File.Exists(ScreenTimePath))
        {
            Save(ScreenTimePath, _screen);
            TrackWeek(save: true);
        }
    }

    /// <summary>For Settings > Privacy.</summary>
    public void ClearScreenTime()
    {
        _screen = new ScreenTimeDay { Date = DateOnly.FromDateTime(DateTime.Now) };
        ClearWeek();
        _screenSince = DateTime.Now;
        SaveScreenTime();
        RefreshDashboard();
    }

    void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        bool locked = e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect;
        bool unlocked = e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect;
        if (locked || unlocked)
        {
            _locked = locked;
            TrackForeground(locked ? IntPtr.Zero : ForegroundWatcher.Foreground()); // Time away isn't screen time.
            if (locked)
            {
                SaveScreenTime();
            }
            else
            {
                ShowGreeting();
                ShowBriefingIfDue(); // The first unlock of the morning.
            }
        }
    });

    /// <summary>Sleep and wake, from the power events.</summary>
    void OnSuspendOrResume(bool suspend) => Dispatcher.BeginInvoke(() =>
    {
        QuietAfterWake();
        TrackForeground(suspend ? IntPtr.Zero : ForegroundWatcher.Foreground());
        if (suspend)
        {
            SaveScreenTime();
        }
    });

    string AppName(string key, string path)
    {
        if (!_appNames.TryGetValue(key, out var name))
        {
            try
            {
                name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                name = null;
            }
            if (string.IsNullOrEmpty(name))
            {
                string bare = Path.GetFileNameWithoutExtension(path);
                name = bare.Length > 0 ? char.ToUpperInvariant(bare[0]) + bare[1..] : key;
            }
            _appNames[key] = name;
        }
        return name;
    }

    ImageSource? AppIcon(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }
        if (!_appIcons.TryGetValue(path, out var image))
        {
            var info = new SHFILEINFO();
            // The program's own icon, at 32 x 32 (as Explorer shows it). None if it was removed or Windows refuses.
            if (File.Exists(path) && SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero && info.hIcon != IntPtr.Zero)
            {
                try
                {
                    var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    source.Freeze();
                    image = source;
                }
                catch (Exception e) when (e is ArgumentException or ExternalException)
                {
                    image = null;
                }
                finally
                {
                    DestroyIcon(info.hIcon);
                }
            }
            _appIcons[path] = image;
        }
        return image;
    }

    const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    // Clipboard history (opt-in, memory only; pinned text and file paths in clipboard-pins.json)

    void UpdateClipboardListener()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return; // Called again from OnSourceInitialized.
        }
        bool listen = _s.ClipboardHistoryEnabled || _s.CopiedActivity || _s.PhoneLinkEnabled;
        if (listen && !_clipListening)
        {
            _clipListening = ClipboardWatcher.Start(_hwnd);
        }
        else if (!listen && _clipListening)
        {
            ClipboardWatcher.Stop(_hwnd);
            _clipListening = false;
        }
        if (!_s.ClipboardHistoryEnabled)
        {
            ForgetClipboard(); // Turning history off forgets everything, pins too.
        }
    }

    void OnClipboardChanged()
    {
        if (Environment.TickCount64 < _ignoreClipboardUntil)
        {
            return;
        }
        if (!IsFromPhone) // The island tells that itself, and the phone has it.
        {
            ShowCopied();
            SendToPhone();
        }
        if (!_s.ClipboardHistoryEnabled || ClipboardWatcher.Read(_hwnd) is not { } copy)
        {
            return;
        }
        var now = DateTimeOffset.Now;
        if (copy.Picture is { } pixels)
        {
            AddClipPicture(pixels, now);
        }
        else if (copy.Files is { } files ? _clips.AddFiles(files, now) : _clips.Add(copy.Text, now, copy.OnlyHere))
        {
            ShowClipboardChange();
        }
    }

    void ShowClipboardChange()
    {
        if (_dashboard)
        {
            View.Dashboard.SetClipboard(_clips.Items, _clips.CanPin, true, DateTimeOffset.Now);
        }
        _sync?.SendClips();
    }

    /// <summary>
    /// Made smaller and compressed off the UI thread (a large screenshot takes a moment);
    /// a picture already kept is found by its pixels and just moves to the top.
    /// </summary>
    async void AddClipPicture(BgraPixels pixels, DateTimeOffset copied)
    {
        try
        {
            var (shrunk, hash, opaque) = await Task.Run(() => ClipPictures.Shrink(pixels));
            var picture = _clips.FindPicture(hash) ?? await Task.Run(() => ClipPictures.Compress(shrunk, hash, opaque));
            if (_s.ClipboardHistoryEnabled && _clips.AddPicture(picture, copied))
            {
                ShowClipboardChange();
            }
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException or IOException or OutOfMemoryException)
        {
            LogMessage?.Invoke($"A copied picture couldn't be kept in clipboard history: {e.Message}");
        }
    }

    /// <summary>Puts an item back on the clipboard. It comes back through WM_CLIPBOARDUPDATE and moves to the top.</summary>
    void CopyFromHistory(ClipboardItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case ClipKind.Files:
                    var list = new System.Collections.Specialized.StringCollection();
                    list.AddRange([.. item.Files]);
                    Clipboard.SetFileDropList(list);
                    break;
                case ClipKind.Picture:
                    Clipboard.SetImage(ClipPictures.Decode(item.Picture!.Data));
                    break;
                default:
                    Clipboard.SetText(item.Text);
                    break;
            }
        }
        catch (Exception e) when (e is ExternalException or ArgumentException or NotSupportedException or IOException or FileFormatException)
        {
            LogMessage?.Invoke($"Copying from clipboard history failed: {e.Message}");
        }
    }

    /// <summary>Pinned text and file lists go to clipboard-pins.json; with nothing pinned the file is deleted.</summary>
    void SaveClipPins()
    {
        var pins = _clips.SavePins();
        if (pins.Pins.Count > 0)
        {
            Save(ClipPinsPath, pins);
            return;
        }
        try
        {
            File.Delete(ClipPinsPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogMessage?.Invoke($"Deleting {Path.GetFileName(ClipPinsPath)} failed: {e.Message}");
        }
    }

    void ForgetClipboard()
    {
        _clips.Clear();
        if (File.Exists(ClipPinsPath))
        {
            SaveClipPins(); // Nothing pinned now: deletes the file.
        }
    }

    /// <summary>For Settings > Privacy: everything, pins too.</summary>
    public void ClearClipboardHistory()
    {
        ForgetClipboard();
        RefreshDashboard();
        _sync?.SendClips();
    }

    // Notes (notes.json on this PC)

    /// <summary>
    /// Adds a note (empty, or starting with <paramref name="text"/>) at the top and opens it in the editor.
    /// Null when there are as many as there can be: none of them goes for a new one.
    /// </summary>
    Note? NewNote(string text = "")
    {
        var d = View.Dashboard;
        if (_notes.Notes.Count >= NotesFile.MaxNotes)
        {
            d.ShowPage(DashPage.Notes);
            d.ShowNoteHint(NotesFile.Full);
            PushActivity(new IslandActivity // Seen when the dashboard closes, as after a search.
            {
                Kind = "notesfull",
                Priority = 2,
                Title = "Not added",
                Value = NotesFile.Full,
                Glyph = "\uE70B",
                Tone = ActivityTone.Bad,
                Duration = TimeSpan.FromSeconds(5),
            });
            return null;
        }
        var note = new Note { Text = text, Updated = DateTimeOffset.Now };
        _notes.Notes.Insert(0, note);
        if (NoteReminder.Sync(note, DateTime.Now))
        {
            UpdateNoteReminderTimer(); // After the insert: the timer runs only for reminders in the list.
        }
        d.ShowPage(DashPage.Notes);
        d.SetNotes(SortedNotes(), note, DateTimeOffset.Now, focusEditor: true);
        ScheduleNotesSave();
        return note;
    }

    /// <summary>
    /// The capture shortcut: opens the dashboard on a new note with the cursor in it, from any app.
    /// Text selected in the app in front starts the note. Esc or a click outside closes it; a note left empty is not kept.
    /// </summary>
    async void QuickCapture()
    {
        if (!IsVisible || !_s.DashboardEnabled || _capturing)
        {
            return;
        }
        // Text selected in the app in front starts the note. Read before the dashboard takes the focus.
        string selected = "";
        if (_s.CaptureSelection && !_isExpanded)
        {
            _capturing = true;
            try
            {
                selected = await SelectedText.ReadAsync(this);
            }
            finally
            {
                _capturing = false;
            }
        }
        if (!_dashboard || !_pinned)
        {
            Expand(pinned: true, dashboard: true);
        }
        if (_captureNote is { } open && string.IsNullOrWhiteSpace(open.Text))
        {
            if (selected.Length > 0)
            {
                open.Text = selected + "\n";
                open.Updated = DateTimeOffset.Now;
                if (NoteReminder.Sync(open, DateTime.Now))
                {
                    UpdateNoteReminderTimer();
                }
                ScheduleNotesSave();
            }
            View.Dashboard.ShowPage(DashPage.Notes); // Pressed again: the empty capture is still there.
            View.Dashboard.SetNotes(SortedNotes(), open, DateTimeOffset.Now, focusEditor: true);
            return;
        }
        _captureNote = NewNote(selected.Length > 0 ? selected + "\n" : "");
    }

    bool _capturing;

    /// <summary>The quick note is done with: kept if anything was written in it.</summary>
    void DropEmptyCapture()
    {
        if (_captureNote is { } captured && string.IsNullOrWhiteSpace(captured.Text))
        {
            _notes.Notes.Remove(captured); // A quick capture closed without typing: nothing to keep.
            ScheduleNotesSave();
        }
        _captureNote = null;
    }

    /// <summary>While IslandX copies the selection itself, the clipboard change isn't the user's: no "Copied", no history.</summary>
    long _ignoreClipboardUntil;

    public void IgnoreClipboardFor(TimeSpan span) => _ignoreClipboardUntil = Environment.TickCount64 + (long)span.TotalMilliseconds;

    List<Note> SortedNotes() => _notes.Notes.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.Updated).ToList();

    void ScheduleNotesSave()
    {
        _notesSaveTimer.Stop();
        _notesSaveTimer.Start();
    }

    void SaveNotes()
    {
        _notesSaveTimer.Stop();
        Save(NotesPath, _notes);
        _sync?.SendNotes();
    }

    /// <summary>For Settings > Privacy.</summary>
    public void DeleteAllNotes()
    {
        _notes.Notes.Clear();
        SaveNotes();
        RefreshDashboard();
    }

    // Weather (opt-in): fetched when the dashboard opens, at most every 30 minutes.

    async void FetchWeatherIfStale() => await RefreshWeatherAsync();

    async Task RefreshWeatherAsync()
    {
        string city = _s.WeatherCity;
        if (!_s.WeatherEnabled || _weatherLoading)
        {
            return;
        }
        if (city.Length == 0)
        {
            _weatherError = "Type your city on the Weather page";
            RefreshDashboard();
            return;
        }
        if (_weather is not null && _weatherCity == city && _weatherError is null
            && DateTimeOffset.Now - _weather.Updated < TimeSpan.FromMinutes(30))
        {
            return;
        }
        _weatherLoading = true;
        try
        {
            _weatherService ??= new WeatherService();
            _weather = await _weatherService.GetAsync(city, _s.TemperatureUnit);
            _weatherCity = city;
            _weatherError = null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException or KeyNotFoundException)
        {
            _weatherCity = city;
            _weatherError = e is InvalidOperationException ? e.Message : "Couldn't reach the weather service";
            LogMessage?.Invoke($"Weather: {e.Message}");
        }
        finally
        {
            _weatherLoading = false;
        }
        RefreshDashboard();
    }

    // Files

    T? Load<T>(string path) where T : class
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 16 * 1024 * 1024)
            {
                return null; // Missing, or too big to be ours.
            }
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), IslandJson.Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            LogMessage?.Invoke($"{Path.GetFileName(path)} could not be read and was ignored: {e.Message}");
            return null;
        }
    }

    void Save<T>(string path, T value, bool onlyUser = false)
    {
        try
        {
            IslandJson.WriteFile(path, value, onlyUser);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogMessage?.Invoke($"Saving {Path.GetFileName(path)} failed: {e.Message}");
        }
    }

    void StopDashboard()
    {
        _focusTickTimer.Stop();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        foreach (var timer in new[] { _dashTimer, _focusEndTimer })
        {
            timer.Stop();
        }
        FlushScreenTime();
        SaveScreenTime();
        DropEmptyCapture(); // IslandX closed with the quick note still open.
        if (_notesSaveTimer.IsEnabled)
        {
            SaveNotes();
        }
        if (_clipListening)
        {
            ClipboardWatcher.Stop(_hwnd);
        }
        _weatherService?.Dispose();
    }
}
