using Windows.Devices.Radios;

namespace IslandX.Services;

/// <summary>
/// Wi-Fi and Bluetooth on/off (Windows.Devices.Radios). Windows asks nothing,
/// but it refuses when "Let apps control device radios" is off in Privacy
/// settings, or for radios a policy or a hardware switch controls.
/// <see cref="Changed"/> comes from a Windows thread: post it to the UI thread.
/// </summary>
public sealed class RadioSwitches : IDisposable
{
    readonly List<Radio> _radios = [];

    public event Action? Changed;

    /// <summary>False when Windows refuses radio control to apps (privacy setting).</summary>
    public bool Allowed { get; private set; }

    public static async Task<RadioSwitches> OpenAsync()
    {
        var r = new RadioSwitches();
        try
        {
            r.Allowed = await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed;
            foreach (var radio in await Radio.GetRadiosAsync())
            {
                if (radio.Kind is RadioKind.WiFi or RadioKind.Bluetooth)
                {
                    radio.StateChanged += r.OnStateChanged;
                    r._radios.Add(radio);
                }
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            r.Allowed = false;
        }
        return r;
    }

    void OnStateChanged(Radio sender, object args) => Changed?.Invoke();

    /// <summary>On, off, or null when the PC has no such radio.</summary>
    public bool? IsOn(RadioKind kind) => _radios.FirstOrDefault(r => r.Kind == kind)?.State switch
    {
        null => null,
        RadioState.On => true,
        _ => false,
    };

    /// <summary>Switches every radio of that kind. Returns false when Windows refused.</summary>
    public async Task<bool> SetAsync(RadioKind kind, bool on)
    {
        bool ok = false;
        foreach (var radio in _radios.Where(r => r.Kind == kind).ToList()) // A copy: closing the page meanwhile empties the list.
        {
            try
            {
                ok |= await radio.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                // Policy or a hardware switch: leave it.
            }
        }
        return ok;
    }

    public void Dispose()
    {
        foreach (var radio in _radios)
        {
            radio.StateChanged -= OnStateChanged;
        }
        _radios.Clear();
    }
}
