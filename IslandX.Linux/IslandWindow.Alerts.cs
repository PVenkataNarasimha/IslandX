using Avalonia.Media.Imaging;
using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// Short messages about the PC: the internet drops or comes back, a Bluetooth device connects, the screen's
/// brightness, a finished download (a click shows it in its folder), a new screenshot (a click opens it).
/// Everything is told by Ubuntu as it happens; nothing polls.
/// </summary>
partial class IslandWindow
{
    readonly Machine _machine = new();
    readonly OnlineTracker _online = new();
    readonly DispatcherTimer _networkSettled = new() { Interval = TimeSpan.FromSeconds(3) };
    DownloadWatcher? _downloads;
    ScreenshotWatcher? _screenshots;
    bool _findingFolders;

    /// <summary>Wi-Fi and devices drop and come back by themselves around sleep: no messages for them until then.</summary>
    DateTime _quietUntil;

    bool IsQuiet => DateTime.UtcNow < _quietUntil;

    void StartAlerts()
    {
        _networkSettled.Tick += (_, _) => ReadNetwork();
        _machine.Network.Changed += SettleNetwork;
        _machine.Bluetooth.DeviceChanged += OnBluetoothDevice;
        _machine.Screen.Changed += OnBrightness;
        _machine.Woke += () => _quietUntil = DateTime.UtcNow.AddSeconds(20);
        _machine.Changed += () =>
        {
            if (IsOpen(DashPage.Controls))
            {
                _dash.ControlsView.Refresh();
            }
        };
        _ = _machine.StartAsync();
        SettleNetwork(); // The first reading is the starting point.
        WatchFolders();
        _cameras.Changed += OnCamera;
        WatchCameras();
        _lockKeys.Changed += (key, on) => Say(Icons.Lock, $"{key} · {(on ? "On" : "Off")}", 1.5);
        WatchLockKeys();
    }

    // Caps Lock and Num Lock

    readonly LockKeys _lockKeys = new();

    void WatchLockKeys()
    {
        if (_s.LockKeysActivity)
        {
            _lockKeys.Start();
        }
        else
        {
            _lockKeys.Stop();
        }
    }

    // Cameras

    readonly CameraWatch _cameras = new();

    void WatchCameras()
    {
        if (_s.SensorActivity)
        {
            _cameras.Start(); // Once; it isn't stopped, only not listened to.
        }
    }

    /// <summary>"Camera on · Firefox", and "Camera off" when no app uses one any more.</summary>
    void OnCamera(string? users)
    {
        if (_s.SensorActivity)
        {
            Say(Icons.Camera, users is null ? "Camera off" : users.Length > 0 ? $"Camera on · {users}" : "Camera on", seconds: users is null ? 2 : 3);
        }
    }

    void StopAlerts()
    {
        _networkSettled.Stop();
        _downloads?.Dispose();
        _screenshots?.Dispose();
        _lockKeys.Dispose();
        _machine.Dispose();
    }

    void OpenUbuntuSettings(string page)
    {
        Show(Face.Compact); // It would cover the window.
        Command.Open("gnome-control-center", page);
    }

    // Internet

    /// <summary>The connection changes in several steps: read it once they are over.</summary>
    void SettleNetwork()
    {
        _networkSettled.Stop();
        _networkSettled.Start();
    }

    async void ReadNetwork()
    {
        _networkSettled.Stop();
        (bool Online, string Name) now;
        try
        {
            now = await _machine.Network.ReadAsync();
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return; // No NetworkManager, or the connection just went: then another change follows.
        }
        if (_online.Report(now.Online, IsQuiet) is not { } online || !_s.NetworkActivity)
        {
            return;
        }
        if (online)
        {
            Say(Icons.Wifi, now.Name.Length > 0 ? $"Back online · {now.Name}" : "Back online", seconds: 3);
        }
        else
        {
            Say(Icons.Warning, "No internet", seconds: 4);
        }
    }

    // Bluetooth and brightness

    void OnBluetoothDevice(string name, bool connected)
    {
        if (_s.BluetoothActivity && !IsQuiet)
        {
            Say(Icons.Bluetooth, $"{name} · {(connected ? "Connected" : "Disconnected")}");
        }
    }

    void OnBrightness()
    {
        if (_s.BrightnessActivity && _machine.Screen.Percent is { } level)
        {
            Say(Icons.Sun, $"{level}%", 1.8, level / 100.0);
        }
    }

    // New files

    /// <summary>Watches the Downloads and Screenshots folders while their messages are on.</summary>
    async void WatchFolders()
    {
        if (!_s.DownloadActivity)
        {
            _downloads?.Dispose();
            _downloads = null;
        }
        if (!_s.ScreenshotActivity)
        {
            _screenshots?.Dispose();
            _screenshots = null;
        }
        bool downloads = _s.DownloadActivity && _downloads is null, screenshots = _s.ScreenshotActivity && _screenshots is null;
        if (_findingFolders || !(downloads || screenshots))
        {
            return;
        }
        _findingFolders = true;
        try
        {
            if (downloads && await UserFolders.FindAsync("DOWNLOAD") is { } folder)
            {
                _downloads = new DownloadWatcher(folder);
                _downloads.Finished += path => Dispatcher.UIThread.Post(() => ShowDownload(path));
            }
            if (screenshots && await UserFolders.FindAsync("PICTURES") is { } pictures && Path.Combine(pictures, "Screenshots") is var shots && Directory.Exists(shots))
            {
                _screenshots = new ScreenshotWatcher(shots);
                _screenshots.Saved += OnScreenshotSaved;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"IslandX: new files aren't watched ({e.Message}).");
        }
        _findingFolders = false;
    }

    void ShowDownload(string path)
    {
        if (_s.DownloadActivity)
        {
            Say(Icons.Download, $"{Path.GetFileName(path)} · Downloaded", seconds: 4, click: () => _machine.Desktop.ShowInFolder(path));
        }
    }

    /// <summary>On the watcher's thread: the small picture is made there, so the island never waits for it.</summary>
    void OnScreenshotSaved(string path)
    {
        Bitmap? picture = null;
        try
        {
            using var file = File.OpenRead(path);
            picture = Bitmap.DecodeToHeight(file, 64);
        }
        catch (Exception)
        {
            // Shown without it: a picture that can't be read is no reason to stop.
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (_s.ScreenshotActivity)
            {
                Say(Icons.Picture, "Screenshot saved · Open", seconds: 4, picture: picture, click: () => Command.Open("xdg-open", path));
            }
        });
    }
}
