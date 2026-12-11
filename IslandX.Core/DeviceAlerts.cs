namespace IslandX.Core;

public enum Sensor { Camera, Microphone }

/// <summary>An app using the camera or a microphone right now: its program's path (or file name when Windows won't say more).</summary>
public sealed record SensorUse(Sensor Sensor, string App);

public static class SensorUsage
{
    /// <summary>What started and what stopped between two readings.</summary>
    public static (IReadOnlyList<SensorUse> Started, IReadOnlyList<SensorUse> Stopped) Diff(IReadOnlySet<SensorUse> before, IReadOnlySet<SensorUse> after) =>
        ([.. after.Where(u => !before.Contains(u))], [.. before.Where(u => !after.Contains(u))]);
}

/// <summary>
/// Bluetooth connections by device name. Windows lists a device paired over both Bluetooth
/// and Bluetooth LE twice; it counts as connected while either is, so it is reported once.
/// </summary>
public sealed class ConnectionTracker
{
    readonly Dictionary<string, (string Name, bool Connected)> _endpoints = [];

    /// <summary>
    /// Records an endpoint's state. Returns the device's new state when it changed
    /// (connected or disconnected as a whole), else null.
    /// </summary>
    public bool? Set(string id, string name, bool connected)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }
        bool before = IsConnected(name);
        _endpoints[id] = (name, connected);
        bool after = IsConnected(name);
        return before == after ? null : after;
    }

    /// <summary>An endpoint went away (the device was unpaired). Returns false when that disconnected the device.</summary>
    public bool? Remove(string id)
    {
        if (!_endpoints.Remove(id, out var gone))
        {
            return null;
        }
        return gone.Connected && !IsConnected(gone.Name) ? false : null;
    }

    public string? NameOf(string id) => _endpoints.TryGetValue(id, out var e) ? e.Name : null;

    bool IsConnected(string name) => _endpoints.Values.Any(e => e.Connected && e.Name == name);
}
