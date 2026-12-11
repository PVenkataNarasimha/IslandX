using System.Management;

namespace IslandX.Services;

/// <summary>
/// Raises <see cref="Changed"/> when the built-in screen's brightness changes (the keys, Windows' slider,
/// adaptive brightness), from WMI's WmiMonitorBrightnessEvent: Windows sends it, nothing is polled.
/// External monitors (DDC/CI) send no such event.
/// </summary>
public sealed class BrightnessWatcher : IDisposable
{
    readonly ManagementEventWatcher _watcher;

    /// <summary>The new brightness, 0-100. Raised on a background thread.</summary>
    public event Action<int>? Changed;

    /// <exception cref="ManagementException">WMI refused the watch.</exception>
    public BrightnessWatcher()
    {
        _watcher = new ManagementEventWatcher(new ManagementScope(@"root\WMI"), new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
        _watcher.EventArrived += (_, e) =>
        {
            if (e.NewEvent["Brightness"] is byte level)
            {
                Changed?.Invoke(level);
            }
        };
        _watcher.Start();
    }

    public void Dispose()
    {
        try
        {
            _watcher.Stop();
        }
        catch (ManagementException)
        {
            // Already stopped.
        }
        _watcher.Dispose();
    }
}
