using System.Diagnostics;
using Microsoft.Win32;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Startup and lifetime: single instance, settings (loaded from JSON,
/// edited in the settings window, reloaded when the file changes), the
/// island and the tray icon.
/// </summary>
public partial class App : Application
{
    // Same name as the C++ version, so the two never run at once (two islands).
    const string MutexName = @"Local\IslandX.SingleInstance";

    // A second start signals one of these: the running instance opens its
    // settings, exits ("IslandX.exe --exit", also for the uninstaller), or opens the reminder
    // whose Windows notification was clicked (Windows starts "IslandX.exe islandx:reminder").
    const string ShowSettingsEventName = @"Local\IslandX.ShowSettings";
    const string ExitEventName = @"Local\IslandX.Exit";
    const string OpenReminderEventName = @"Local\IslandX.OpenReminder";

    Mutex? _mutex;
    EventWaitHandle? _showSettingsEvent, _exitEvent, _openReminderEvent;
    RegisteredWaitHandle? _showSettingsWait, _exitWait, _openReminderWait;
    IslandWindow? _island;
    TrayIcon? _tray;
    SettingsStore? _store;
    DateTime _settingsStamp; // When settings.json was last read or written by this instance.
    IslandSettings _settings = new();
    SettingsWindow? _settingsWindow;
    SettingsViewModel? _settingsVm;
    UpdateController? _updates;
    FileSystemWatcher? _watcher;
    readonly DispatcherTimer _reloadTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    static string Folder => SettingsStore.DefaultDirectory;
    static string LogPath => Path.Combine(Folder, "islandx-app.log");
    static string OldLogPath => Path.Combine(Folder, "islandx-app.old.log");
    const long MaxLogBytes = 1 << 20;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool exitRequested = e.Args.Any(a => a.Equals("--exit", StringComparison.OrdinalIgnoreCase));
        _mutex = new Mutex(true, MutexName, out bool isFirst);
        if (exitRequested || !isFirst)
        {
            _mutex.Dispose();
            _mutex = null;
            if (exitRequested)
            {
                if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exitEvent))
                {
                    exitEvent.Set();
                    exitEvent.Dispose();
                }
            }
            else if (e.Args.Any(a => a.StartsWith(Services.ReminderNotification.Link, StringComparison.OrdinalIgnoreCase))
                && EventWaitHandle.TryOpenExisting(OpenReminderEventName, out var reminder))
            {
                reminder.Set();
                reminder.Dispose();
            }
            else if (EventWaitHandle.TryOpenExisting(ShowSettingsEventName, out var other))
            {
                other.Set();
                other.Dispose();
            }
            else
            {
                // The running instance is the C++ version, which has no such event.
                MessageBox.Show("Another version of IslandX is already running. Exit it from its tray icon first.",
                    "IslandX", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }
        DispatcherUnhandledException += OnUnhandledException;
        // The island is a small transparent (layered) window that WPF copies back through
        // the CPU anyway, so software rendering costs little and keeps WPF from loading the
        // GPU drivers: about 150 MB less memory, and the NVIDIA GPU is never woken.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        Directory.CreateDirectory(Folder);
        // Install.ps1 leaves this when the folder copy started with Windows: keep that for the installed one.
        string carryStartup = Path.Combine(Folder, "enable-startup");
        if (AppPackage.IsPackaged && File.Exists(carryStartup))
        {
            File.Delete(carryStartup);
            if (Autostart.SetEnabled(true) is { } refused)
            {
                Log($"Startup not carried over: {refused}");
            }
        }
        _store = new SettingsStore(Path.Combine(Folder, "settings.json"));
        var loaded = _store.Load();
        _settings = loaded.Settings;
        if (ThemePresets.ForMode(_settings, SystemTheme.IsLight()) is { } now)
        {
            _settings.Theme = now; // Windows changed mode while IslandX was closed.
        }
        if (!loaded.FileExists || loaded.Migrated)
        {
            _store.Save(_settings); // A starting file the user can edit, or the old one brought up to date.
        }
        _settingsStamp = SettingsStamp();

        _island = new IslandWindow();
        // The tray first: applying settings can already report a shortcut conflict through it.
        _tray = new TrayIcon(_island, OpenSettings, OpenSettingsFolder, () => Shutdown());
        _island.HotkeyFailed += text => _tray.ShowMessage("Keyboard shortcut unavailable",
            $"{text} is already used by another app. Choose another in Settings > Shortcuts.",
            TrayIcon.MessageKind.Warning);
        _island.Moved += (x, y) =>
        {
            var moved = IslandJson.Clone(_settings);
            moved.OffsetX = x;
            moved.OffsetY = y;
            OnSettingsEdited(moved);
            _settingsVm?.Reload(moved);
        };
        _island.LogMessage += Log;
        _island.SettingsRequested += OpenSettings;
        _island.SettingsEdit += edit =>
        {
            var edited = IslandJson.Clone(_settings);
            edit(edited);
            OnSettingsEdited(edited.Normalize());
            _settingsVm?.Reload(edited);
        };
        _island.Apply(_settings);
        _island.Show();
        _updates = new UpdateController(_island, _settings, Folder, SaveNow, Log);
        if (loaded.Error is not null)
        {
            ReportSettingsError(loaded.Error);
        }
        else if (!loaded.FileExists)
        {
            new WelcomeWindow(_settings).Show(); // The first start.
        }

        _saveTimer.Tick += (_, _) => SaveNow();
        WatchSettingsFile();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _showSettingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName);
        _showSettingsWait = ThreadPool.RegisterWaitForSingleObject(_showSettingsEvent,
            (_, _) => Dispatcher.BeginInvoke(OpenSettings), null, Timeout.Infinite, executeOnlyOnce: false);
        _openReminderEvent = new EventWaitHandle(false, EventResetMode.AutoReset, OpenReminderEventName);
        _openReminderWait = ThreadPool.RegisterWaitForSingleObject(_openReminderEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _island?.OpenLastReminder()), null, Timeout.Infinite, executeOnlyOnce: false);
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
            (_, _) => Dispatcher.BeginInvoke(() => Shutdown()), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_saveTimer.IsEnabled)
        {
            SaveNow(); // Don't lose the last edit.
        }
        _showSettingsWait?.Unregister(null);
        _showSettingsEvent?.Dispose();
        _exitWait?.Unregister(null);
        _exitEvent?.Dispose();
        _openReminderWait?.Unregister(null);
        _openReminderEvent?.Dispose();
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _watcher?.Dispose();
        _reloadTimer.Stop();
        _settingsWindow?.Close();
        _updates?.Dispose();
        _tray?.Dispose();
        _island?.Close();
        if (_mutex is not null)
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
        base.OnExit(e);
    }

    // Settings window

    void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }
            _settingsWindow.Activate();
            return;
        }
        _settingsVm = new SettingsViewModel(_settings);
        _settingsVm.Changed += OnSettingsEdited;
        _settingsWindow = new SettingsWindow(_settingsVm, _island!, _updates!, Folder);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsVm.Changed -= OnSettingsEdited;
            _settingsWindow = null;
            _settingsVm = null;
            // Settings is the biggest one-off allocation: give its memory back once it is gone,
            // instead of holding it until the next natural collection (measured: +25 MB kept).
            var collect = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            collect.Tick += (_, _) =>
            {
                collect.Stop();
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            };
            collect.Start();
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>An edit in the settings window: apply it now, save shortly after.</summary>
    void OnSettingsEdited(IslandSettings settings)
    {
        if (ThemePresets.ForMode(settings, SystemTheme.IsLight()) is { } theme)
        {
            // Following Windows was just turned on, or the theme for the current mode was changed.
            settings.Theme = theme;
            Dispatcher.BeginInvoke(() => _settingsVm?.Reload(_settings));
        }
        _settings = settings;
        _island!.Apply(settings);
        _updates?.ApplySettings(settings);
        _saveTimer.Stop();
        _saveTimer.Start(); // Debounced: a slider drag saves once.
    }

    /// <summary>Windows switched between light and dark mode (also raised for other changes, which change nothing here).</summary>
    void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }
        Dispatcher.BeginInvoke(() =>
        {
            if (_island is not null && ThemePresets.ForMode(_settings, SystemTheme.IsLight()) is { } theme)
            {
                var edited = IslandJson.Clone(_settings);
                edited.Theme = theme;
                OnSettingsEdited(edited);
                _settingsVm?.Reload(edited);
            }
        });
    }

    void SaveNow()
    {
        _saveTimer.Stop();
        // Another program wrote the file since we last read it (an editor, or another IslandX: during an
        // update the closing old version and the starting new one overlap). Theirs is newer: take it
        // instead of overwriting it.
        if (SettingsStamp() != _settingsStamp)
        {
            Log("settings.json changed outside this IslandX; reloading it instead of saving over it.");
            ReloadSettings();
            return;
        }
        try
        {
            _store!.Save(_settings);
            _settingsStamp = SettingsStamp();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"Saving settings failed: {e}");
            _tray?.ShowMessage("IslandX couldn't save settings", e.Message, TrayIcon.MessageKind.Warning);
        }
    }

    // Live reload: edits to settings.json made outside IslandX apply when the file is saved.

    void WatchSettingsFile()
    {
        _reloadTimer.Tick += (_, _) =>
        {
            _reloadTimer.Stop();
            ReloadSettings();
        };
        _watcher = new FileSystemWatcher(Folder, "settings.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        // Debounced: editors often save in several steps.
        FileSystemEventHandler changed = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _reloadTimer.Stop();
            _reloadTimer.Start();
        });
        _watcher.Changed += changed;
        _watcher.Created += changed;
        _watcher.Renamed += (s, e) => changed(s, e);
        _watcher.EnableRaisingEvents = true;
    }

    void ReloadSettings()
    {
        var loaded = _store!.Load();
        _settingsStamp = SettingsStamp();
        if (loaded.Error is not null)
        {
            ReportSettingsError(loaded.Error); // Keep the current settings.
            return;
        }
        if (!loaded.FileExists || SameSettings(loaded.Settings, _settings))
        {
            return; // Our own save, or nothing that matters changed.
        }
        _settings = loaded.Settings;
        _island!.Apply(_settings);
        _updates?.ApplySettings(_settings);
        _settingsVm?.Reload(_settings);
    }

    DateTime SettingsStamp() => File.GetLastWriteTimeUtc(_store!.FilePath);

    static bool SameSettings(IslandSettings a, IslandSettings b) =>
        JsonSerializer.Serialize(a, IslandJson.Options) == JsonSerializer.Serialize(b, IslandJson.Options);

    void ReportSettingsError(string error)
    {
        Log($"settings.json could not be read: {error}");
        _tray?.ShowMessage("IslandX settings error",
            "settings.json has an error, so IslandX kept its current settings. " +
            "Details are in islandx-app.log.", TrayIcon.MessageKind.Warning);
    }

    static void OpenSettingsFolder() =>
        Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true });

    void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log($"Unhandled error: {e.Exception}");
        MessageBox.Show($"IslandX hit an error and will close.\n\n{e.Exception.Message}\n\nDetails: {LogPath}",
            "IslandX", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
        Shutdown(1);
    }

    static void Log(string message)
    {
        try
        {
            // An error that repeats for months must not fill the disk: past 1 MB the log starts
            // over, and only the previous one is kept (at most 2 MB in all).
            if (new FileInfo(LogPath) is { Exists: true, Length: > MaxLogBytes })
            {
                File.Move(LogPath, OldLogPath, overwrite: true);
            }
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the app down.
        }
    }
}
