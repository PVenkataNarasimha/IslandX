using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Services;

/// <summary>
/// Measures CPU (GetSystemTimes), memory (GlobalMemoryStatusEx), GPU and disk
/// (performance counters through PDH) and network (interface byte counts).
/// Every value is a difference between two readings, so the first
/// <see cref="Sample"/> returns nulls for them. Create it when the monitor
/// is shown and dispose it when it is hidden: nothing runs in between.
/// Temperatures are not here: Windows has no public API for them.
/// </summary>
public sealed class SystemMonitor : IDisposable
{
    const uint PDH_FMT_DOUBLE = 0x00000200;
    const uint PDH_MORE_DATA = 0x800007D2;

    IntPtr _query, _gpu, _diskIdle;
    long _idle, _kernel, _user;
    long _down, _up;
    long _netTicks;
    bool _primed;

    /// <summary>Raised once per failing source, with a message for the log.</summary>
    public event Action<string>? Error;

    public SystemMonitor()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0)
        {
            _query = IntPtr.Zero;
            return;
        }
        // English names work whatever the Windows display language.
        if (PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gpu) != 0)
        {
            _gpu = IntPtr.Zero; // No GPU counters (old driver, or a VM).
        }
        if (PdhAddEnglishCounterW(_query, @"\PhysicalDisk(_Total)\% Idle Time", IntPtr.Zero, out _diskIdle) != 0)
        {
            _diskIdle = IntPtr.Zero;
        }
        PdhCollectQueryData(_query);
    }

    public SystemSample Sample()
    {
        double? cpu = null, gpu = null, disk = null, down = null, up = null;

        if (GetSystemTimes(out long idle, out long kernel, out long user))
        {
            if (_primed)
            {
                cpu = SystemStats.CpuPercent(_idle, _kernel, _user, idle, kernel, user);
            }
            (_idle, _kernel, _user) = (idle, kernel, user);
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        bool memOk = GlobalMemoryStatusEx(ref mem);
        const double Gb = 1024.0 * 1024 * 1024;

        if (_query != IntPtr.Zero && PdhCollectQueryData(_query) == 0)
        {
            if (_gpu != IntPtr.Zero)
            {
                var engines = ReadArray(_gpu);
                gpu = engines is null ? null : SystemStats.GpuPercent(engines);
            }
            if (_diskIdle != IntPtr.Zero && ReadValue(_diskIdle) is { } diskIdle)
            {
                disk = Math.Clamp(100 - diskIdle, 0, 100);
            }
        }

        try
        {
            long rx = 0, tx = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus == OperationalStatus.Up
                    && nic.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                {
                    var stats = nic.GetIPStatistics();
                    rx += stats.BytesReceived;
                    tx += stats.BytesSent;
                }
            }
            long now = Stopwatch.GetTimestamp();
            if (_primed && now > _netTicks)
            {
                double seconds = (now - _netTicks) / (double)Stopwatch.Frequency;
                // An adapter that disappeared makes the total drop: show 0, not a negative rate.
                down = Math.Max(0, rx - _down) / seconds;
                up = Math.Max(0, tx - _up) / seconds;
            }
            (_down, _up, _netTicks) = (rx, tx, now);
        }
        catch (NetworkInformationException e)
        {
            Report("network", e.Message);
        }

        _primed = true;
        return new SystemSample(
            cpu,
            memOk ? mem.dwMemoryLoad : null,
            memOk ? (mem.ullTotalPhys - mem.ullAvailPhys) / Gb : 0,
            memOk ? mem.ullTotalPhys / Gb : 0,
            gpu,
            disk,
            down,
            up);
    }

    readonly HashSet<string> _reported = [];

    void Report(string source, string message)
    {
        if (_reported.Add(source))
        {
            Error?.Invoke($"System monitor: {source} unavailable: {message}");
        }
    }

    static double? ReadValue(IntPtr counter)
    {
        if (PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, IntPtr.Zero, out var v) != 0 || v.CStatus > 1)
        {
            return null; // Needs two readings first, or no data.
        }
        return v.DoubleValue;
    }

    /// <summary>Every instance of a wildcard counter; Windows re-expands the list on each collect.</summary>
    static List<(string, double)>? ReadArray(IntPtr counter)
    {
        uint size = 0;
        uint status = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero);
        if (status != PDH_MORE_DATA || size == 0)
        {
            return null;
        }
        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out count, buffer) != 0)
            {
                return null;
            }
            // PDH_FMT_COUNTERVALUE_ITEM_W: name pointer, then the value (8-byte aligned): 24 bytes on x64.
            int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
            var list = new List<(string, double)>((int)count);
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(buffer + i * itemSize);
                if (item.Value.CStatus <= 1 && Marshal.PtrToStringUni(item.Name) is { } name)
                {
                    list.Add((name, item.Value.DoubleValue));
                }
            }
            return list;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            PdhCloseQuery(_query); // Also frees its counters.
            _query = _gpu = _diskIdle = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Explicit)]
    struct PDH_FMT_COUNTERVALUE
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public IntPtr Name;
        public PDH_FMT_COUNTERVALUE Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out PDH_FMT_COUNTERVALUE value);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll")]
    static extern uint PdhCloseQuery(IntPtr query);
}
