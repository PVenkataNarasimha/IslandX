using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// Processor, memory, disk, network and graphics use, from macOS's own counters.
/// Each <see cref="Read"/> covers the time since the one before, so the first has no rates yet.
/// </summary>
sealed unsafe partial class SystemMonitor
{
    (long Idle, long Kernel, long User)? _cpu;
    (long Down, long Up) _net;
    long _disk, _at;

    public SystemSample Read()
    {
        long at = Environment.TickCount64;
        double seconds = _at == 0 ? 0 : (at - _at) / 1000.0;
        _at = at;

        var cpu = Cpu();
        double? cpuUse = _cpu is { } a && cpu is { } b ? SystemStats.CpuPercent(a.Idle, a.Kernel, a.User, b.Idle, b.Kernel, b.User) : null;
        _cpu = cpu;

        long disk = Sum("IOBlockStorageDriver", "Statistics", "Total Time (Read)", "Total Time (Write)");
        double? busy = seconds > 0 ? Math.Clamp((disk - _disk) / (seconds * 1e7), 0, 100) : null; // Nanoseconds.
        _disk = disk;

        var net = Net();
        double? Rate(long before, long now) => seconds > 0 ? Math.Max(0, now - before) / seconds : null; // Less than before: unplugged.
        var (down, up) = (Rate(_net.Down, net.Down), Rate(_net.Up, net.Up));
        _net = net;

        const double Gb = 1024 * 1024 * 1024;
        double used = MemoryUsed(), total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long gpu = Sum("IOAccelerator", "PerformanceStatistics", "Device Utilization %");
        return new SystemSample(cpuUse, 100 * used / total, used / Gb, total / Gb, Math.Clamp(gpu, 0, 100), busy, down, up);
    }

    static (long Idle, long Kernel, long User)? Cpu()
    {
        const int CpuLoad = 3;
        uint* n = stackalloc uint[4]; // User, system, idle, nice.
        uint count = 4;
        return host_statistics(Host, CpuLoad, n, ref count) == 0 ? (n[2], (long)n[1] + n[2], (long)n[0] + n[3]) : null; // Kernel with idle in it, as SystemStats takes it.
    }

    /// <summary>As Activity Monitor counts it: apps, what can't be moved, and what is compressed.</summary>
    static double MemoryUsed()
    {
        const int Memory = 4;
        uint* n = stackalloc uint[38]; // vm_statistics64: some of its numbers are twice as big, so they are counted in halves.
        uint count = 38;
        if (host_statistics64(Host, Memory, n, ref count) != 0 || host_page_size(Host, out nint page) != 0)
        {
            return 0;
        }
        const int Wired = 3, Purgeable = 22, Compressed = 32, Internal = 35;
        return ((double)n[Internal] - n[Purgeable] + n[Wired] + n[Compressed]) * page;
    }

    /// <summary>Real adapters only: a VPN's traffic also counts on the one it goes through.</summary>
    static (long Down, long Up) Net()
    {
        long down = 0, up = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.Name.StartsWith("en", StringComparison.Ordinal)))
            {
                var s = n.GetIPStatistics();
                (down, up) = (down + s.BytesReceived, up + s.BytesSent);
            }
        }
        catch (NetworkInformationException)
        {
            // One went away just now.
        }
        return (down, up);
    }

    /// <summary>Adds up numbers in a table that each driver of this kind keeps.</summary>
    static long Sum(string driver, string table, params string[] names)
    {
        long sum = 0;
        if (IOServiceGetMatchingServices(0, IOServiceMatching(driver), out uint drivers) != 0)
        {
            return 0;
        }
        using var pool = new ObjC.Pool();
        while (IOIteratorNext(drivers) is not 0 and var one)
        {
            nint numbers = IORegistryEntryCreateCFProperty(one, ObjC.String(table), 0, 0);
            if (numbers != 0)
            {
                sum += names.Sum(n => CF.Number(numbers, n) ?? 0);
                CF.Release(numbers);
            }
            IOObjectRelease(one);
        }
        IOObjectRelease(drivers);
        return sum;
    }

    static readonly uint Host = mach_host_self();

    const string System = "/usr/lib/libSystem.B.dylib", IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";

    [LibraryImport(System)]
    private static partial uint mach_host_self();

    [LibraryImport(System)]
    private static partial int host_statistics(uint host, int kind, uint* numbers, ref uint count);

    [LibraryImport(System)]
    private static partial int host_statistics64(uint host, int kind, uint* numbers, ref uint count);

    [LibraryImport(System)]
    private static partial int host_page_size(uint host, out nint size);

    [LibraryImport(IOKit, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint IOServiceMatching(string name);

    [LibraryImport(IOKit)]
    private static partial int IOServiceGetMatchingServices(uint port, nint matching, out uint found);

    [LibraryImport(IOKit)]
    private static partial uint IOIteratorNext(uint iterator);

    [LibraryImport(IOKit)]
    private static partial nint IORegistryEntryCreateCFProperty(uint entry, nint key, nint allocator, uint options);

    [LibraryImport(IOKit)]
    private static partial int IOObjectRelease(uint item);
}
