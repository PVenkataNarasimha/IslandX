using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// Processor, memory, disk, network and (on AMD) graphics use, from Linux's own counters.
/// Each <see cref="Read"/> covers the time since the one before, so the first has no rates yet.
/// </summary>
sealed class SystemMonitor
{
    (long Idle, long Kernel, long User)? _cpu;
    Dictionary<string, long> _disks = [];
    (long Down, long Up) _net;
    long _at;

    readonly string? _gpu = Files("/sys/class/drm", "card*").Select(c => Path.Combine(c, "device", "gpu_busy_percent")).FirstOrDefault(File.Exists);

    public SystemSample Read()
    {
        long at = Environment.TickCount64;
        double seconds = _at == 0 ? 0 : (at - _at) / 1000.0;
        _at = at;

        var cpu = LinuxStats.Cpu(Text("/proc/stat"));
        double? cpuUse = _cpu is { } a && cpu is { } b ? SystemStats.CpuPercent(a.Idle, a.Kernel, a.User, b.Idle, b.Kernel, b.User) : null;
        _cpu = cpu;

        // Real hardware only: not a virtual adapter whose traffic also counts on the real one, or a disk image.
        var disks = LinuxStats.Disks(Text("/proc/diskstats"), d => Directory.Exists($"/sys/block/{d}/device"));
        double? busiest = seconds > 0 && disks.Count > 0
            ? Math.Clamp(disks.Max(d => d.Value - _disks.GetValueOrDefault(d.Key, d.Value)) / (seconds * 10), 0, 100) : null;
        _disks = disks;

        var net = LinuxStats.Network(Text("/proc/net/dev"), n => Directory.Exists($"/sys/class/net/{n}/device"));
        double? Rate(long before, long now) => seconds > 0 ? Math.Max(0, now - before) / seconds : null; // Less than before: unplugged.
        var (down, up) = (Rate(_net.Down, net.Down), Rate(_net.Up, net.Up));
        _net = net;

        const double Gb = 1024 * 1024 * 1024;
        var (used, total) = LinuxStats.Memory(Text("/proc/meminfo")) ?? (0, 0);
        double? gpu = _gpu is not null && double.TryParse(Text(_gpu), out double g) ? g : null;
        return new SystemSample(cpuUse, total > 0 ? 100 * used / total : null, used / Gb, total / Gb, gpu, busiest, down, up);
    }

    static string[] Files(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetDirectories(folder, pattern) : [];

    static string Text(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
