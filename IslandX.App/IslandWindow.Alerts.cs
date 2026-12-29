using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Short device alerts on the island: Bluetooth devices connecting, apps starting or stopping the
/// camera or microphone, a screenshot saved (click it to open), a download finished (click to show it),
/// the internet dropping or coming back, the screen's brightness, and Caps Lock or Num Lock.
/// Each is event driven and only watches while its setting is on.
/// </summary>
public partial class IslandWindow
{
    BluetoothWatcher? _bluetooth;
    SensorWatcher? _sensors;
    ScreenshotWatcher? _screenshots;
    DownloadWatcher? _downloads;
    BrightnessWatcher? _brightnessWatch;
    NetworkWatcher? _network;
    bool _lockKeys;
    string? _screenshotPath, _downloadPath;
    bool _captureDeviceWatch;
    readonly OnlineTracker _online = new();

    /// <summary>The connection changes in steps: read it once they have settled.</summary>
    readonly DispatcherTimer _networkSettle = new() { Interval = TimeSpan.FromSeconds(3) };
    bool _networkSettleWired;

    /// <summary>Devices and Wi-Fi reconnect by themselves after sleep: no alerts for them until then.</summary>
    long _wakeQuietUntil;

    /// <summary>From <see cref="Apply"/>: starts or stops each watcher to match the settings.</summary>
    void ApplyAlerts()
    {
        _bluetooth = Watch(_bluetooth, _s.BluetoothActivity, "Bluetooth", () =>
        {
            var w = new BluetoothWatcher();
            w.Changed += (name, connected) => Dispatcher.BeginInvoke(() => ShowBluetooth(name, connected));
            return w;
        });
        _sensors = Watch(_sensors, _s.SensorActivity || _s.CallTimer, "Camera and microphone", () =>
        {
            var w = SensorWatcher.Start();
            w.Changed += (started, stopped) => Dispatcher.BeginInvoke(() => ShowSensors(started, stopped));
            if (w.Problems.Length > 0)
            {
                LogMessage?.Invoke("Camera and microphone: " + w.Problems);
            }
            return w;
        });
        if (_sensors is not null && !_captureDeviceWatch)
        {
            try
            {
                // A headset plugged in: watch its microphone too.
                Windows.Media.Devices.MediaDevice.DefaultAudioCaptureDeviceChanged += OnCaptureDeviceChanged;
                _captureDeviceWatch = true;
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException)
            {
                LogMessage?.Invoke("Microphone: can't follow device changes: " + e.Message);
            }
        }
        _screenshots = Watch(_screenshots, _s.ScreenshotActivity, "Screenshots", () =>
        {
            var w = new ScreenshotWatcher(KnownFolders.Path(KnownFolders.Screenshots) ?? throw new DirectoryNotFoundException("No Screenshots folder"));
            w.Saved += OnScreenshotSaved;
            return w;
        });
        _downloads = Watch(_downloads, _s.DownloadActivity, "Downloads", () =>
        {
            var w = new DownloadWatcher(KnownFolders.Path(KnownFolders.Downloads) ?? throw new DirectoryNotFoundException("No Downloads folder"));
            w.Finished += path => Dispatcher.BeginInvoke(() => ShowDownload(path));
            return w;
        });
        _brightnessWatch = Watch(_brightnessWatch, _s.BrightnessActivity, "Brightness", () =>
        {
            var w = new BrightnessWatcher();
            w.Changed += level => Dispatcher.BeginInvoke(() => ShowBrightness(level));
            return w;
        });
        bool networkWasOn = _network is not null;
        _network = Watch(_network, _s.NetworkActivity, "Network", () =>
        {
            var w = new NetworkWatcher();
            w.Changed += () => Dispatcher.BeginInvoke(SettleNetwork);
            return w;
        });
        if (_network is not null && !networkWasOn)
        {
            SettleNetwork(); // The first reading is the starting point.
        }
        UpdateLockKeys();
        if (!_s.CallTimer || _sensors is null)
        {
            StopCalls();
        }
    }

    T? Watch<T>(T? current, bool on, string what, Func<T> start) where T : class, IDisposable
    {
        if (on && current is null)
        {
            try
            {
                return start();
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or IOException or ArgumentException
                                       or System.Management.ManagementException)
            {
                LogMessage?.Invoke($"{what}: not watched: {e.Message}");
                return null;
            }
        }
        if (!on && current is not null)
        {
            current.Dispose();
            return null;
        }
        return current;
    }

    void OnCaptureDeviceChanged(object? sender, object e) => Dispatcher.BeginInvoke(() =>
    {
        _sensors?.Dispose();
        _sensors = null;
        ApplyAlerts();
        if (_sensors is not null)
        {
            _calls.StopAllExcept(_sensors.InUse(Sensor.Microphone), DateTimeOffset.Now); // The new watcher reports no stops for them.
        }
    });

    void StopAlerts()
    {
        if (_captureDeviceWatch)
        {
            Windows.Media.Devices.MediaDevice.DefaultAudioCaptureDeviceChanged -= OnCaptureDeviceChanged;
            _captureDeviceWatch = false;
        }
        _bluetooth?.Dispose();
        _bluetooth = null;
        _sensors?.Dispose();
        _sensors = null;
        _screenshots?.Dispose();
        _screenshots = null;
        _downloads?.Dispose();
        _downloads = null;
        _brightnessWatch?.Dispose();
        _brightnessWatch = null;
        _network?.Dispose();
        _network = null;
        _networkSettle.Stop();
        if (_lockKeys)
        {
            LockKeys.Stop();
            _lockKeys = false;
        }
    }

    // Bluetooth

    /// <summary>Sleep and wake: devices and Wi-Fi drop and come back by themselves, which needs no alert.</summary>
    void QuietAfterWake() => _wakeQuietUntil = Environment.TickCount64 + 20_000;

    bool WakeQuiet => Environment.TickCount64 < _wakeQuietUntil;

    void ShowBluetooth(string name, bool connected)
    {
        if (!_s.BluetoothActivity || WakeQuiet)
        {
            return;
        }
        PushActivity(new IslandActivity
        {
            Kind = "bluetooth " + name, // Each its own: two earbuds or a mouse and keyboard together both show.
            Priority = 2,
            Title = name,
            Value = connected ? "Connected" : "Disconnected",
            Glyph = "",
            Tone = connected ? ActivityTone.Good : ActivityTone.Normal,
            Duration = TimeSpan.FromSeconds(2.5),
            DismissOnOpen = true,
        });
    }

    // Camera and microphone

    void ShowSensors(IReadOnlyList<SensorUse> started, IReadOnlyList<SensorUse> stopped)
    {
        TrackCalls(started, stopped);
        foreach (var use in stopped)
        {
            ShowSensor(use, on: false);
        }
        foreach (var use in started)
        {
            ShowSensor(use, on: true);
        }
    }

    void ShowSensor(SensorUse use, bool on)
    {
        if (!_s.SensorActivity || (use.Sensor == Sensor.Microphone && _s.CallTimer))
        {
            return; // With the call timer on, the timer and "Call ended" say it for the microphone.
        }
        bool camera = use.Sensor == Sensor.Camera;
        PushActivity(new IslandActivity
        {
            Kind = "sensor " + use.Sensor + " " + use.App, // On replaces off for the same app and device.
            Priority = on ? 2 : 1,
            Title = (camera ? "Camera" : "Microphone") + (on ? " on" : " off"),
            Value = AppName(Path.GetFileName(use.App).ToLowerInvariant(), use.App), // As screen time names it: "Google Chrome".
            Glyph = camera ? "" : "",
            // Green for the camera and orange for the microphone, like the dots on phones.
            Tone = !on ? ActivityTone.Normal : camera ? ActivityTone.Good : ActivityTone.Caution,
            Duration = TimeSpan.FromSeconds(on ? 3 : 2),
            DismissOnOpen = true,
        });
    }

    // Screenshots

    /// <summary>On the watcher's thread: the thumbnail is made there, so the island never waits for the picture.</summary>
    void OnScreenshotSaved(string path)
    {
        BitmapImage? thumbnail = null;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // Read now; the file isn't kept open.
            image.DecodePixelHeight = 64;
            image.StreamSource = file;
            image.EndInit();
            image.Freeze();
            thumbnail = image;
        }
        catch (Exception)
        {
            // Shown without it: a picture that can't be read, or isn't written to its end yet, is no reason to stop.
        }
        Dispatcher.BeginInvoke(() => ShowScreenshot(path, thumbnail));
    }

    void ShowScreenshot(string path, BitmapImage? thumbnail)
    {
        if (!_s.ScreenshotActivity)
        {
            return;
        }
        _screenshotPath = path;
        View.SetThumbnail(path, thumbnail);
        PushActivity(new IslandActivity
        {
            Kind = "screenshot",
            Priority = 2,
            Title = "Screenshot saved",
            Value = "Open",
            Glyph = "",
            ImagePath = path,
            Duration = TimeSpan.FromSeconds(4),
            DismissOnOpen = true,
        });
    }

    /// <summary>
    /// A click on the island while it shows a screenshot opens the picture (in Photos, or the user's viewer);
    /// while it shows a download or a file from the phone, its folder opens with the file selected (a click never runs a downloaded file).
    /// </summary>
    bool OpenFileOnClick()
    {
        string? kind = KindOnIsland;
        string? path = kind switch { "screenshot" => _screenshotPath, "download" => _downloadPath, PhoneArrivalKind => _phoneFile, _ => null };
        if (path is null || !File.Exists(path))
        {
            return false;
        }
        if (!_isExpanded && _activities.Current?.Kind == kind)
        {
            NextActivity(); // Done with: it doesn't stay on the island behind the window it opened.
        }
        if (kind is "download" or PhoneArrivalKind)
        {
            Collapse(restoreFocus: false);
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                LogMessage?.Invoke($"Showing {path} failed: {e.Message}");
            }
        }
        else
        {
            OpenWindowsPage(path);
        }
        return true;
    }

    // Downloads

    void ShowDownload(string path)
    {
        if (!_s.DownloadActivity)
        {
            return;
        }
        _downloadPath = path;
        PushActivity(new IslandActivity
        {
            Kind = "download",
            Priority = 2,
            Title = Path.GetFileName(path),
            Value = "Downloaded",
            Glyph = "\uE896",
            Tone = ActivityTone.Good,
            Duration = TimeSpan.FromSeconds(4),
            DismissOnOpen = true,
        });
    }

    // Brightness

    void ShowBrightness(int level)
    {
        if (!_s.BrightnessActivity || _isExpanded)
        {
            return; // The open island has its own slider.
        }
        PushActivity(new IslandActivity
        {
            Kind = "brightness",
            Priority = 2,
            Title = "Brightness",
            Value = $"{level}%",
            Glyph = "\uE706",
            Level = level / 100.0,
            Duration = TimeSpan.FromSeconds(1.6),
            DismissOnOpen = true,
        });
    }

    // Internet

    /// <summary>Waits for the connection to settle (each change comes in several steps), then reads it.</summary>
    void SettleNetwork()
    {
        if (!_networkSettleWired)
        {
            _networkSettleWired = true;
            _networkSettle.Tick += async (_, _) =>
            {
                _networkSettle.Stop();
                var (online, name) = await Task.Run(NetworkWatcher.Read); // Windows' check can take a moment.
                ShowNetwork(online, name);
            };
        }
        _networkSettle.Stop();
        _networkSettle.Start();
    }

    void ShowNetwork(bool online, string name)
    {
        if (_network is null || _online.Report(online, quiet: WakeQuiet) is not { } change)
        {
            return;
        }
        PushActivity(new IslandActivity
        {
            Kind = "network",
            Priority = change ? 2 : 3,
            Title = change ? "Back online" : "No internet",
            Value = change ? name : "",
            Glyph = change ? "\uE774" : "\uE7BA",
            Tone = change ? ActivityTone.Good : ActivityTone.Bad,
            Duration = TimeSpan.FromSeconds(change ? 3 : 4),
            DismissOnOpen = true,
        });
    }

    // Caps Lock and Num Lock

    void UpdateLockKeys()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return; // Called again from OnSourceInitialized.
        }
        if (_s.LockKeysActivity && !_lockKeys)
        {
            _lockKeys = LockKeys.Start(_hwnd);
            if (!_lockKeys)
            {
                LogMessage?.Invoke("Caps Lock: raw keyboard input refused: " + Marshal.GetLastWin32Error());
            }
        }
        else if (!_s.LockKeysActivity && _lockKeys)
        {
            LockKeys.Stop();
            _lockKeys = false;
        }
    }

    void OnRawInput(IntPtr lParam)
    {
        int vk = LockKeys.ReleasedLockKey(lParam);
        if (vk != 0)
        {
            // After Windows has finished with the key, so its new state is the one read.
            Dispatcher.BeginInvoke(() => ShowLockKey(vk), DispatcherPriority.Background);
        }
    }

    void ShowLockKey(int vk)
    {
        if (!_s.LockKeysActivity || _isExpanded)
        {
            return;
        }
        bool on = LockKeys.IsOn(vk);
        PushActivity(new IslandActivity
        {
            Kind = "lockkey",
            Priority = 2,
            Title = vk == LockKeys.VK_CAPITAL ? "Caps Lock" : "Num Lock",
            Value = on ? "On" : "Off",
            Glyph = "",
            Tone = on ? ActivityTone.Good : ActivityTone.Normal,
            Duration = TimeSpan.FromSeconds(1.4),
            DismissOnOpen = true,
        });
    }
}
