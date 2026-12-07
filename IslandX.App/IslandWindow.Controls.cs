using System.ComponentModel;
using System.Diagnostics;
using IslandX.Services;
using Windows.Devices.Radios;

namespace IslandX.App;

/// <summary>
/// The dashboard's Controls page. Volume, microphone, brightness and radios are opened
/// when the page is shown and released when it closes, so nothing listens
/// or runs at idle. Brightness calls are slow (DDC/CI): they run on a
/// worker, and slider moves made meanwhile collapse into the latest value.
/// </summary>
public partial class IslandWindow
{
    bool _controlsOpen;
    AudioVolume? _volume, _mic;
    RadioSwitches? _radios;
    List<BrightnessDisplay>? _brightness;
    readonly Dictionary<BrightnessDisplay, int> _brightnessPending = [];
    readonly List<BrightnessDisplay> _brightnessRetired = [];
    bool _brightnessBusy;
    int _controlsGeneration;
    string? _radioNote;

    void InitControls()
    {
        var d = View.Dashboard;
        d.VolumeChanged += v => _volume?.SetVolume(v);
        d.MuteToggled += () =>
        {
            if (_volume is { IsAvailable: true } vol)
            {
                vol.SetMuted(!vol.Muted);
                d.SetVolume(true, vol.Volume, vol.Muted);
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
        d.RadioToggled += ToggleRadio;
        d.SettingsLinkClicked += uri =>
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
        };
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

        d.SetBrightness(null);
        bool wantRadios = _s.ControlsRadios;
        if (wantRadios)
        {
            d.SetRadios(null, null, null);
        }
        else
        {
            d.HideRadios();
        }
        var findBrightness = Task.Run(Brightness.Find);
        var radios = wantRadios ? await RadioSwitches.OpenAsync() : null;
        var found = await findBrightness;

        if (!_controlsOpen || generation != _controlsGeneration)
        {
            radios?.Dispose(); // Closed (or reopened) while we were looking.
            found.ForEach(b => b.Dispose());
            return;
        }
        if (radios is not null)
        {
            _radios = radios;
            _radios.Changed += () => Dispatcher.BeginInvoke(ShowRadios);
            _radioNote = radios.Allowed ? null : "Windows doesn't let apps switch radios. Turn on \"Let apps control device radios\" in Privacy settings.";
            ShowRadios();
        }
        _brightness = found;
        d.SetBrightness(found.Select(b => (b.Name, b.Percent)).ToList());
    }

    void CloseControls()
    {
        _volume?.Dispose();
        _volume = null;
        _mic?.Dispose();
        _mic = null;
        _radios?.Dispose();
        _radios = null;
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

    void ShowRadios()
    {
        if (_radios is { } r)
        {
            View.Dashboard.SetRadios(r.IsOn(RadioKind.WiFi), r.IsOn(RadioKind.Bluetooth), _radioNote);
        }
    }

    async void ToggleRadio(RadioKind kind)
    {
        if (_radios is not { } r || r.IsOn(kind) is not { } on)
        {
            return;
        }
        if (!await r.SetAsync(kind, !on))
        {
            _radioNote = "Windows refused: a policy, airplane mode or a hardware switch may control this radio.";
        }
        else
        {
            _radioNote = null;
        }
        ShowRadios();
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

    /// <summary>Settings changed: hide or reopen the page so it matches them.</summary>
    void ApplyControls()
    {
        View.Dashboard.SetControlsAvailable(_s.ControlsEnabled);
        View.Dashboard.SetShortcuts(_s.ControlShortcutIds ?? []);
        if (_controlsOpen)
        {
            _controlsOpen = false;
            CloseControls();
            RefreshControls();
        }
    }

    void StopControls()
    {
        _controlsOpen = false;
        CloseControls();
    }
}
