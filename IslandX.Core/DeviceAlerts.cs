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

/// <summary>
/// Whether the PC is online, reported only when it changes. The first reading is the starting point;
/// a reading taken while <paramref name="quiet"/> (just after sleep) updates it without a report.
/// </summary>
public sealed class OnlineTracker
{
    bool? _online;

    /// <summary>The new state when it changed and isn't quiet, else null.</summary>
    public bool? Report(bool online, bool quiet = false)
    {
        bool? before = _online;
        _online = online;
        return before is null || before == online || quiet ? null : online;
    }
}

/// <summary>Downloads: a browser writes to a temporary name and renames the file when it is complete.</summary>
public static class Downloads
{
    static readonly string[] Partial = [".crdownload", ".part", ".partial", ".download", ".opdownload"]; // Chrome and Edge, Firefox, others, Safari, Opera.

    /// <summary>True when a rename from <paramref name="oldName"/> to <paramref name="newName"/> finishes a download.</summary>
    public static bool Finished(string oldName, string newName) =>
        IsPartial(oldName) && !PhoneFiles.IsTempName(oldName) && !IsPartial(newName) && !newName.StartsWith('.') && !newName.EndsWith(".ini", StringComparison.OrdinalIgnoreCase);

    static bool IsPartial(string name) => Partial.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}
