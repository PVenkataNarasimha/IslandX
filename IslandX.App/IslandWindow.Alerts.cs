using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Short device alerts on the island: Bluetooth devices connecting, apps starting or stopping the
/// camera or microphone, a screenshot saved (click it to open), and Caps Lock or Num Lock.
/// Each is event driven and only watches while its setting is on.
/// </summary>
public partial class IslandWindow
{
    BluetoothWatcher? _bluetooth;
    SensorWatcher? _sensors;
    ScreenshotWatcher? _screenshots;
    bool _lockKeys;
    string? _screenshotPath;
    bool _captureDeviceWatch;

    /// <summary>Devices reconnect by themselves after sleep: no Bluetooth alerts until then.</summary>
    long _bluetoothQuietUntil;

    /// <summary>From <see cref="Apply"/>: starts or stops each watcher to match the settings.</summary>
    void ApplyAlerts()
    {
        _bluetooth = Watch(_bluetooth, _s.BluetoothActivity, "Bluetooth", () =>
        {
            var w = new BluetoothWatcher();
            w.Changed += (name, connected) => Dispatcher.BeginInvoke(() => ShowBluetooth(name, connected));
            return w;
        });
        _sensors = Watch(_sensors, _s.SensorActivity, "Camera and microphone", () =>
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
            var w = new ScreenshotWatcher();
            w.Saved += OnScreenshotSaved;
            return w;
        });
        UpdateLockKeys();
    }

    T? Watch<T>(T? current, bool on, string what, Func<T> start) where T : class, IDisposable
    {
        if (on && current is null)
        {
            try
            {
                return start();
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or IOException or ArgumentException)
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
        if (_lockKeys)
        {
            LockKeys.Stop();
            _lockKeys = false;
        }
    }

    // Bluetooth

    /// <summary>Sleep and wake: devices drop and come back by themselves, which needs no alert.</summary>
    void QuietBluetooth() => _bluetoothQuietUntil = Environment.TickCount64 + 20_000;

    void ShowBluetooth(string name, bool connected)
    {
        if (!_s.BluetoothActivity || Environment.TickCount64 < _bluetoothQuietUntil)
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
        if (!_s.SensorActivity)
        {
            return;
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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            // Shown without the picture.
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

    /// <summary>A click on the island while it shows a screenshot: opens the picture (in Photos, or the user's viewer).</summary>
    bool OpenScreenshotOnClick()
    {
        if (KindOnIsland != "screenshot" || _screenshotPath is not { } path || !File.Exists(path))
        {
            return false;
        }
        if (!_isExpanded && _activities.Current?.Kind == "screenshot")
        {
            NextActivity(); // Done with: it doesn't stay on the island behind the viewer.
        }
        OpenWindowsPage(path);
        return true;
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
