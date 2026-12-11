using IslandX.Core;
using Windows.Devices.Enumeration;

namespace IslandX.Services;

/// <summary>
/// Raises <see cref="Changed"/> when a paired Bluetooth device connects or disconnects.
/// Event driven (a Windows device watcher); the devices found at start are not reported.
/// </summary>
public sealed class BluetoothWatcher : IDisposable
{
    readonly DeviceWatcher _watcher;
    readonly ConnectionTracker _tracker = new();
    readonly Lock _lock = new();
    bool _ready;

    /// <summary>The device's name and whether it is now connected. Raised on a background thread.</summary>
    public event Action<string, bool>? Changed;

    /// <exception cref="System.Runtime.InteropServices.COMException">Windows refused the watcher.</exception>
    public BluetoothWatcher()
    {
        _watcher = DeviceInformation.CreateWatcher(BluetoothDevices.Selector, [BluetoothDevices.IsConnected], DeviceInformationKind.AssociationEndpoint);
        _watcher.Added += (_, d) => Record(d.Id, d.Name, IsConnected(d.Properties));
        _watcher.Updated += (_, u) =>
        {
            if (u.Properties.TryGetValue(BluetoothDevices.IsConnected, out var c) && c is bool connected)
            {
                Record(u.Id, null, connected);
            }
        };
        _watcher.Removed += (_, u) =>
        {
            string? name;
            bool? state;
            lock (_lock)
            {
                name = _tracker.NameOf(u.Id);
                state = _tracker.Remove(u.Id);
            }
            if (state is { } s && name is not null)
            {
                Changed?.Invoke(name, s);
            }
        };
        _watcher.EnumerationCompleted += (_, _) =>
        {
            lock (_lock)
            {
                _ready = true;
            }
        };
        _watcher.Start();
    }

    void Record(string id, string? name, bool connected)
    {
        bool? state;
        lock (_lock)
        {
            name ??= _tracker.NameOf(id);
            if (name is null)
            {
                return;
            }
            state = _tracker.Set(id, name, connected);
            if (!_ready)
            {
                return; // What was already connected at start.
            }
        }
        if (state is { } s)
        {
            Changed?.Invoke(name, s);
        }
    }

    static bool IsConnected(IReadOnlyDictionary<string, object> properties) =>
        properties.TryGetValue(BluetoothDevices.IsConnected, out var c) && c is true;

    public void Dispose()
    {
        try
        {
            if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                _watcher.Stop();
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Already stopping.
        }
    }
}
