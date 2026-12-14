using System.Diagnostics;
using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Services;

/// <summary>
/// Raises <see cref="Changed"/> when an app starts or stops using the camera or a microphone:
/// cameras from Media Foundation's sensor activity monitor, microphones from Core Audio's
/// capture sessions. Both are Windows callbacks; nothing is polled, recorded or sent anywhere.
/// What is already in use when the watch starts is not reported.
/// </summary>
public sealed class SensorWatcher : IDisposable
{
    readonly SensorActivity? _camera;
    readonly MicrophoneSessions? _microphone;
    readonly Lock _lock = new();
    readonly Dictionary<Sensor, HashSet<SensorUse>> _inUse = [];

    /// <summary>What started and what stopped. Raised on a Windows thread.</summary>
    public event Action<IReadOnlyList<SensorUse>, IReadOnlyList<SensorUse>>? Changed;

    /// <summary>Why a device isn't watched (the other one still is); empty when both are.</summary>
    public string Problems { get; } = "";

    /// <summary>
    /// Starts watching. The COM objects are made, and later released, on a thread-pool (MTA) thread:
    /// Core Audio sends an STA no session news, and the camera monitor's objects can't cross apartments.
    /// </summary>
    /// <exception cref="IOException">Neither the camera nor the microphones can be watched.</exception>
    public static SensorWatcher Start() => Task.Run(() => new SensorWatcher()).GetAwaiter().GetResult();

    SensorWatcher()
    {
        try
        {
            _camera = new SensorActivity();
            _camera.Report += streams => Update(Sensor.Camera, streams.Select(s => s.ProcessId));
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException)
        {
            Problems += "camera: " + e.Message + " ";
        }
        try
        {
            _microphone = new MicrophoneSessions();
            _microphone.Changed += pids => Update(Sensor.Microphone, pids);
            _microphone.Refresh(); // What records now: the starting point.
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            Problems += "microphone: " + e.Message;
        }
        if (_camera is null && _microphone is null)
        {
            throw new IOException(Problems);
        }
    }

    /// <summary>The apps using the camera or a microphone now, as last reported.</summary>
    public IReadOnlyList<string> InUse(Sensor sensor)
    {
        lock (_lock)
        {
            return _inUse.TryGetValue(sensor, out var uses) ? [.. uses.Select(u => u.App)] : [];
        }
    }

    void Update(Sensor sensor, IEnumerable<int> processIds)
    {
        var now = processIds.Distinct().Select(pid => new SensorUse(sensor, AppPath(pid))).Where(u => u.App.Length > 0).ToHashSet();
        IReadOnlyList<SensorUse> started, stopped;
        lock (_lock)
        {
            if (!_inUse.TryGetValue(sensor, out var before))
            {
                _inUse[sensor] = now; // The first report: in use already at start.
                return;
            }
            (started, stopped) = SensorUsage.Diff(before, now);
            _inUse[sensor] = now;
        }
        if (started.Count > 0 || stopped.Count > 0)
        {
            Changed?.Invoke(started, stopped);
        }
    }

    /// <summary>The program's path, or for an app Windows won't open (elevated) its name ("obs64.exe").</summary>
    static string AppPath(int pid)
    {
        string path = ForegroundWatcher.ProcessPathOf((uint)pid);
        if (path.Length > 0)
        {
            return path;
        }
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName + ".exe";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return ""; // Already exited.
        }
    }

    public void Dispose() => Task.Run(() =>
    {
        try
        {
            _camera?.Dispose();
            _microphone?.Dispose();
        }
        catch (Exception e) when (e is COMException or InvalidComObjectException or InvalidCastException)
        {
            // The service went away first; nothing left to release.
        }
    }).Wait(TimeSpan.FromSeconds(2));
}
