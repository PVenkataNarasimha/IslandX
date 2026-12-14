using System.ComponentModel;
using System.Diagnostics;
using IslandX.Core;
using IslandX.Services;
using Windows.Devices.Radios;

namespace IslandX.App;

/// <summary>
/// The dashboard's Controls page. Volume, microphone, brightness and radios are opened
/// when the page is shown and released when it closes, so nothing listens
/// or runs at idle. Brightness calls are slow (DDC/CI): they run on a
/// worker, and slider moves made meanwhile collapse into the latest value.
/// Every switch shows "working" until Windows answers, and its new state is
/// read back from Windows, never assumed.
/// </summary>
public partial class IslandWindow
{
    bool _controlsOpen;
    AudioVolume? _volume, _mic;
    RadioSwitches? _radios;
    bool _radiosLoading;
    readonly HashSet<RadioKind> _radioBusy = [];
    List<BrightnessDisplay>? _brightness;
    readonly Dictionary<BrightnessDisplay, int> _brightnessPending = [];
    readonly List<BrightnessDisplay> _brightnessRetired = [];
    bool _brightnessBusy;
    int _controlsGeneration;
    string? _radioNote;
    bool _controlsRadiosShown;

    // Wi-Fi details
    WiFiNetworks? _wifi;
    string? _wifiProblem, _wifiSsid, _wifiNote, _wifiBusy;
    IReadOnlyList<WiFiNetwork>? _wifiList;

    // Display details
    Projection _projection;
    IReadOnlyCollection<Projection> _projectionsPossible = [];
    IReadOnlyList<RefreshRates>? _rates;
    string? _displayBusy, _displayNote;

    // Power mode
    PowerModeReading? _power;
    PowerMode? _powerBusy;
    string? _powerNote;

    void InitControls()
    {
        var d = View.Dashboard;
        d.VolumeChanged += v => _volume?.SetVolume(v);
        d.MuteToggled += () =>
        {
            if (_volume is { IsAvailable: true } vol)
            {
                vol.SetMuted(!vol.Muted);
                d.SetVolume(true, vol.Volume, vol.Muted); // Read back from Windows.
            }
        };
        d.BrightnessChanged += (index, percent) =>
        {
            if (_brightness is { } list && index < list.Count)
            {
                _brightnessPending[list[index]] = percent;
                RunBrightness();
            }
        };
        d.MicChanged += v => _mic?.SetVolume(v);
        d.MicMuteToggled += () =>
        {
            if (_mic is { IsAvailable: true } mic)
            {
                mic.SetMuted(!mic.Muted);
                d.SetMic(true, mic.Volume, mic.Muted);
            }
        };
        d.QuickTileClicked += OnQuickTile;
        d.QuickDetailChanged += OnQuickDetail;
        d.QuickDetailRefresh += () => OnQuickDetail(d.Detail);
        d.WiFiConnectRequested += ConnectWiFi;
        d.WiFiDisconnectRequested += DisconnectWiFi;
        d.ProjectionChosen += SetProjection;
        d.RefreshRateChosen += SetRefreshRate;
        d.PowerModeChosen += SetPowerMode;
        d.SettingsLinkClicked += OpenWindowsPage;
    }

    void OpenWindowsPage(string uri)
    {
        Collapse(restoreFocus: false);
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Win32Exception e)
        {
            LogMessage?.Invoke($"Opening {uri} failed: {e.Message}");
        }
    }

    /// <summary>Opens or releases the controls to match what is on screen.</summary>
    void RefreshControls()
    {
        bool open = _dashboard && _isExpanded && IsVisible && View.Dashboard.Page == DashPage.Controls;
        if (open == _controlsOpen)
        {
            return;
        }
        _controlsOpen = open;
        if (open)
        {
            OpenControls();
        }
        else
        {
            CloseControls();
        }
    }

    async void OpenControls()
    {
        int generation = ++_controlsGeneration;
        var d = View.Dashboard;
        _volume = new AudioVolume();
        _volume.Changed += (v, muted) => Dispatcher.BeginInvoke(() =>
        {
            if (_volume is not null)
            {
                View.Dashboard.SetVolume(true, v, muted); // Keys, the taskbar flyout, another app.
            }
        });
        d.SetVolume(_volume.IsAvailable, _volume.Volume, _volume.Muted);
        _mic = new AudioVolume(microphone: true);
        _mic.Changed += (v, muted) => Dispatcher.BeginInvoke(() =>
        {
            if (_mic is not null)
            {
                View.Dashboard.SetMic(true, v, muted);
            }
        });
        d.SetMic(_mic.IsAvailable, _mic.Volume, _mic.Muted);
        d.SetDeviceNames(null, null);
        ShowDeviceNames(generation);

        d.SetBrightness(null, []);
        _controlsRadiosShown = _s.ControlsRadios;
        _radiosLoading = _controlsRadiosShown;
        _radioNote = null;
        UpdateTiles();
        var findBrightness = Task.Run(Brightness.FindAll);
        var findProjection = Task.Run(DisplayControl.CurrentProjection);
        var findPower = Task.Run(PowerModeControl.Read);
        var radios = _controlsRadiosShown ? await RadioSwitches.OpenAsync() : null;
        var found = await findBrightness;
        var projection = await findProjection;
        var power = await findPower;

        if (!_controlsOpen || generation != _controlsGeneration)
        {
            radios?.Dispose(); // Closed (or reopened) while we were looking.
            found.Adjustable.ForEach(b => b.Dispose());
            return;
        }
        _projection = projection;
        SetPowerReading(power);
        _radiosLoading = false;
        if (radios is not null)
        {
            _radios = radios;
            _radios.Changed += () => Dispatcher.BeginInvoke(OnRadiosChanged);
            _radioNote = radios.Allowed ? null : "Windows doesn't let apps switch radios. Turn on \"Let apps control device radios\" in Privacy settings.";
        }
        _brightness = found.Adjustable;
        d.SetBrightness(found.Adjustable.Select(b => (b.Name, b.Percent)).ToList(), found.Fixed);
        UpdateTiles();
        RefreshConnectedSsid(generation);
    }

    void CloseControls()
    {
        View.Dashboard.CloseDetail();
        _volume?.Dispose();
        _volume = null;
        _mic?.Dispose();
        _mic = null;
        _radios?.Dispose();
        _radios = null;
        _radioBusy.Clear();
        _wifi = null;
        _wifiList = null;
        _wifiBusy = _wifiNote = _wifiSsid = _wifiProblem = null;
        _power = null;
        _powerBusy = null;
        if (_brightness is { } list)
        {
            _brightnessRetired.AddRange(list); // Disposed once the worker is done with them.
            _brightness = null;
            RunBrightness();
        }
    }

    async void ShowDeviceNames(int generation)
    {
        string? output = await AudioVolume.DefaultNameAsync(microphone: false);
        string? input = await AudioVolume.DefaultNameAsync(microphone: true);
        if (_controlsOpen && generation == _controlsGeneration)
        {
            View.Dashboard.SetDeviceNames(output, input);
        }
    }

    // Tiles

    /// <summary>Puts the current, confirmed state of everything on the tiles.</summary>
    void UpdateTiles()
    {
        var d = View.Dashboard;
        RadioTile("wifi", RadioKind.WiFi, "No Wi-Fi adapter");
        RadioTile("bluetooth", RadioKind.Bluetooth, "No Bluetooth radio");

        bool quiet = _s.NotificationsQuiet;
        d.SetTile("focus", quiet ? TileState.On : TileState.Off, quiet ? "Quiet" : "Off",
            "IslandX Focus: holds back IslandX's notification pop-ups. It doesn't change Windows' Do not disturb.");

        var b = _battery;
        if (!b.HasBattery)
        {
            d.SetTile("battery", TileState.Unavailable, "No battery", "This PC has no battery.");
        }
        else
        {
            string level = b.Percent >= 0 ? $"{b.Percent}%" : "Battery";
            string status = b.Saver ? $"{level} · Saver" : b.Charging ? $"{level} · Charging" : b.AcOnline ? $"{level} · Plugged in" : level;
            // Windows has no public API to switch Battery saver: the tile shows it and opens Windows' page.
            d.SetTile("battery", b.Saver ? TileState.On : TileState.Off, status,
                "Battery saver is switched in Windows Settings (Windows gives apps no switch for it).");
        }

        d.SetTile("display", TileState.Off, _projection switch
        {
            Projection.PcScreenOnly => "PC screen only",
            Projection.Duplicate => "Duplicate",
            Projection.Extend => "Extend",
            Projection.SecondScreenOnly => "Second screen",
            _ => "Modes, refresh",
        });
        d.SetTile("power", TileState.Off, _power switch
        {
            null => "…",
            { Mode: { } mode } => PowerModeOverlays.ShortName(mode),
            { Available: true } => "Custom", // A mode Windows 11 doesn't list (an OEM's own).
            _ => "In Settings",
        });
        d.SetControlsNote(_radioNote);
    }

    void RadioTile(string id, RadioKind kind, string missing)
    {
        var d = View.Dashboard;
        if (!_controlsRadiosShown)
        {
            d.SetTile(id, TileState.Unavailable, "", visible: false);
            return;
        }
        if (_radiosLoading || _radios is null)
        {
            d.SetTile(id, TileState.Busy, "Checking…");
            return;
        }
        if (!_radios.Allowed)
        {
            d.SetTile(id, TileState.Unavailable, "Not allowed", _radioNote);
            return;
        }
        bool? on = _radios.IsOn(kind);
        if (on is null)
        {
            d.SetTile(id, TileState.Unavailable, missing, $"Windows reports no {(kind == RadioKind.WiFi ? "Wi-Fi adapter" : "Bluetooth radio")} on this PC (or it is turned off in Device Manager).");
            return;
        }
        if (_radioBusy.Contains(kind))
        {
            d.SetTile(id, TileState.Busy, on.Value ? "Turning off…" : "Turning on…");
            return;
        }
        string status = !on.Value ? "Off" : kind == RadioKind.WiFi ? _wifiSsid ?? "Not connected" : "On";
        d.SetTile(id, on.Value ? TileState.On : TileState.Off, status);
    }

    void OnQuickTile(string id)
    {
        switch (id)
        {
            case "wifi":
                ToggleRadio(RadioKind.WiFi);
                break;
            case "bluetooth":
                ToggleRadio(RadioKind.Bluetooth);
                break;
            case "focus":
                SettingsEdit?.Invoke(s => s.NotificationsQuiet = !s.NotificationsQuiet); // Comes back through Apply -> UpdateTiles.
                break;
            case "battery":
                OpenWindowsPage("ms-settings:batterysaver");
                break;
        }
    }

    void OnRadiosChanged()
    {
        if (_radios is null)
        {
            return;
        }
        UpdateTiles();
        RefreshConnectedSsid(_controlsGeneration);
        if (View.Dashboard.Detail == QuickDetail.WiFi && _wifiBusy is null)
        {
            ShowWiFiDetail();
        }
    }

    async void ToggleRadio(RadioKind kind)
    {
        if (_radios is not { } r || r.IsOn(kind) is not { } on || !_radioBusy.Add(kind))
        {
            return;
        }
        int generation = _controlsGeneration;
        UpdateTiles();
        bool accepted = await r.SetAsync(kind, !on);
        if (generation != _controlsGeneration || _radios != r)
        {
            return; // The page closed meanwhile.
        }
        _radioBusy.Remove(kind);
        // The state shown is what Windows reports now, not what was asked for.
        bool confirmed = r.IsOn(kind) == !on;
        _radioNote = accepted && confirmed ? null
            : "Windows refused: airplane mode, a policy or a hardware switch may control this radio.";
        if (kind == RadioKind.WiFi && !on)
        {
            _wifiSsid = null; // Reconnecting takes a few seconds; the radio event refreshes it.
        }
        UpdateTiles();
        RefreshConnectedSsid(generation);
        if (kind == RadioKind.WiFi && View.Dashboard.Detail == QuickDetail.WiFi)
        {
            ScanWiFi();
        }
    }

    // Wi-Fi

    async Task<WiFiNetworks?> OpenWiFiAsync()
    {
        if (_wifi is null && _wifiProblem is null)
        {
            var (wifi, problem) = await WiFiNetworks.OpenAsync();
            if (!_controlsOpen)
            {
                return null;
            }
            (_wifi, _wifiProblem) = (wifi, problem);
        }
        return _wifi;
    }

    async void RefreshConnectedSsid(int generation)
    {
        if (_radios?.IsOn(RadioKind.WiFi) != true)
        {
            return;
        }
        if (await OpenWiFiAsync() is not { } wifi)
        {
            return;
        }
        string? ssid = await wifi.ConnectedSsidAsync();
        if (generation == _controlsGeneration && _controlsOpen && ssid != _wifiSsid)
        {
            _wifiSsid = ssid;
            UpdateTiles();
        }
    }

    void ShowWiFiDetail() =>
        View.Dashboard.ShowWiFi(new WiFiDetailView(_radios?.IsOn(RadioKind.WiFi), _wifiList, _wifiProblem ?? _wifiNote, _wifiBusy));

    async void ScanWiFi()
    {
        _wifiList = null;
        ShowWiFiDetail();
        if (_radios?.IsOn(RadioKind.WiFi) != true)
        {
            return; // Off (the panel says so) or no adapter.
        }
        int generation = _controlsGeneration;
        if (await OpenWiFiAsync() is not { } wifi)
        {
            ShowWiFiDetail();
            return;
        }
        var list = await wifi.ScanAsync();
        if (generation != _controlsGeneration || !_controlsOpen)
        {
            return;
        }
        _wifiList = list;
        _wifiSsid = list.FirstOrDefault(n => n.Connected)?.Ssid ?? await wifi.ConnectedSsidAsync();
        UpdateTiles();
        ShowWiFiDetail();
    }

    async void ConnectWiFi(string ssid, string? password)
    {
        if (_wifi is not { } wifi || _wifiBusy is not null)
        {
            return;
        }
        int generation = _controlsGeneration;
        _wifiBusy = ssid;
        _wifiNote = null;
        ShowWiFiDetail();
        string? error = await wifi.ConnectAsync(ssid, password);
        password = null; // Only Windows keeps it (in its own Wi-Fi profile).
        if (generation != _controlsGeneration || !_controlsOpen)
        {
            return;
        }
        _wifiBusy = null;
        _wifiNote = error is null ? null : $"{ssid}: {error}";
        ScanWiFi(); // The list and tile show what Windows reports afterwards.
    }

    async void DisconnectWiFi()
    {
        if (_wifi is not { } wifi || _wifiBusy is not null || _wifiSsid is not { } ssid)
        {
            return;
        }
        int generation = _controlsGeneration;
        _wifiBusy = ssid;
        _wifiNote = null;
        ShowWiFiDetail();
        wifi.Disconnect();
        await Task.Delay(1500); // Windows reports the change shortly after.
        if (generation != _controlsGeneration || !_controlsOpen)
        {
            return;
        }
        _wifiBusy = null;
        string? now = await wifi.ConnectedSsidAsync();
        if (now == ssid)
        {
            _wifiNote = "Windows kept the connection.";
        }
        _wifiSsid = now;
        ScanWiFi();
    }

    // Details

    void OnQuickDetail(QuickDetail detail)
    {
        switch (detail)
        {
            case QuickDetail.WiFi:
                _wifiNote = null;
                ScanWiFi();
                break;
            case QuickDetail.Bluetooth:
                LoadBluetooth();
                break;
            case QuickDetail.Display:
                _displayNote = null;
                LoadDisplay();
                break;
            case QuickDetail.Power:
                _powerNote = null;
                LoadPower();
                break;
        }
    }

    async void LoadBluetooth()
    {
        View.Dashboard.ShowBluetooth(null, null);
        var devices = await BluetoothDevices.PairedAsync();
        string? note = _radios?.IsOn(RadioKind.Bluetooth) == false ? "Bluetooth is off: paired devices can't connect until it is on." : null;
        View.Dashboard.ShowBluetooth(devices, note);
    }

    void ShowDisplayDetail() =>
        View.Dashboard.ShowDisplay(new DisplayDetailView(_projection, _projectionsPossible, _rates, _displayNote, _displayBusy));

    async void LoadDisplay()
    {
        ShowDisplayDetail();
        var (projection, possible, rates) = await Task.Run(() =>
        {
            var current = DisplayControl.CurrentProjection();
            var can = new[] { Projection.PcScreenOnly, Projection.Duplicate, Projection.Extend, Projection.SecondScreenOnly }
                .Where(DisplayControl.CanProject).ToList();
            return (current, can, DisplayControl.Rates());
        });
        if (!_controlsOpen)
        {
            return;
        }
        (_projection, _projectionsPossible, _rates) = (projection, possible, rates);
        if (_projectionsPossible.Count <= 1 && _displayNote is null)
        {
            _displayNote = "Only one display is connected: project modes need a second one.";
        }
        UpdateTiles();
        ShowDisplayDetail();
    }

    async void SetProjection(Projection mode)
    {
        if (_displayBusy is not null)
        {
            return;
        }
        _displayBusy = mode.ToString();
        _displayNote = null;
        ShowDisplayDetail();
        bool ok = await Task.Run(() => DisplayControl.SetProjection(mode));
        _displayBusy = null;
        _displayNote = ok ? null : "Windows didn't switch the display mode.";
        LoadDisplay();
    }

    async void SetRefreshRate(string device, int hz)
    {
        if (_displayBusy is not null)
        {
            return;
        }
        _displayBusy = $"{device}@{hz}";
        _displayNote = null;
        ShowDisplayDetail();
        bool ok = await Task.Run(() => DisplayControl.SetRefreshRate(device, hz));
        _displayBusy = null;
        _displayNote = ok ? null : $"Windows refused {hz} Hz for this display.";
        LoadDisplay();
    }

    // Power mode

    void ShowPowerDetail() => View.Dashboard.ShowPower(new PowerDetailView(_power, _powerNote, _powerBusy));

    /// <summary>Keeps a reading; a failed one (not just a PC without power modes) is logged.</summary>
    void SetPowerReading(PowerModeReading reading)
    {
        if (reading.Failed && reading.Unavailable != _power?.Unavailable)
        {
            LogMessage?.Invoke($"Power mode: {reading.Unavailable}");
        }
        _power = reading;
    }

    async void LoadPower()
    {
        ShowPowerDetail();
        var reading = await Task.Run(PowerModeControl.Read);
        if (!_controlsOpen)
        {
            return;
        }
        SetPowerReading(reading);
        UpdateTiles();
        ShowPowerDetail();
    }

    async void SetPowerMode(PowerMode mode)
    {
        if (_powerBusy is not null || _power is not { Available: true })
        {
            return;
        }
        int generation = _controlsGeneration;
        _powerBusy = mode;
        _powerNote = null;
        ShowPowerDetail();
        string? error = await Task.Run(() => PowerModeControl.Set(mode));
        if (generation != _controlsGeneration || !_controlsOpen)
        {
            return;
        }
        _powerBusy = null;
        if (error is not null)
        {
            _powerNote = error;
            LogMessage?.Invoke($"Power mode: setting {PowerModeOverlays.Name(mode)} failed: {error}");
        }
        LoadPower(); // The panel and tile show what Windows reports afterwards.
    }

    /// <summary>Applies pending brightness values one at a time on a worker; then disposes retired displays.</summary>
    async void RunBrightness()
    {
        if (_brightnessBusy)
        {
            return;
        }
        _brightnessBusy = true;
        while (_brightnessPending.Count > 0)
        {
            var (display, percent) = _brightnessPending.First();
            _brightnessPending.Remove(display);
            if (!_brightnessRetired.Contains(display))
            {
                await Task.Run(() => display.Set(percent));
            }
        }
        foreach (var display in _brightnessRetired)
        {
            display.Dispose();
        }
        _brightnessRetired.Clear();
        _brightnessBusy = false;
    }

    /// <summary>Settings changed: update the tiles; reopen only when the radio choice changed.</summary>
    void ApplyControls()
    {
        View.Dashboard.SetControlsAvailable(_s.ControlsEnabled);
        View.Dashboard.SetShortcuts(_s.ControlShortcutIds ?? []);
        if (_controlsOpen && _s.ControlsRadios != _controlsRadiosShown)
        {
            _controlsOpen = false;
            CloseControls();
            RefreshControls();
        }
        else if (_controlsOpen)
        {
            UpdateTiles();
        }
    }

    /// <summary>The battery changed (WM_POWERBROADCAST): the battery tile follows while the page shows.</summary>
    void RefreshBatteryTile()
    {
        if (_controlsOpen)
        {
            UpdateTiles();
        }
    }

    void StopControls()
    {
        _controlsOpen = false;
        CloseControls();
    }
}
