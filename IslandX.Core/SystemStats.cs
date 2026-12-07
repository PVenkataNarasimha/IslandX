using System.Globalization;

namespace IslandX.Core;

/// <summary>
/// One reading of the system monitor. A null value is unavailable (first
/// reading, or Windows doesn't provide it on this PC).
/// </summary>
public sealed record SystemSample(
    double? Cpu,
    double? Memory,
    double MemoryUsedGb,
    double MemoryTotalGb,
    double? Gpu,
    double? Disk,
    double? DownBytesPerSecond,
    double? UpBytesPerSecond);

/// <summary>The arithmetic behind the system monitor, kept apart from Windows so it is testable.</summary>
public static class SystemStats
{
    /// <summary>
    /// CPU use in percent from two GetSystemTimes readings. Kernel time
    /// includes idle time, as Windows reports it.
    /// </summary>
    public static double? CpuPercent(long idle0, long kernel0, long user0, long idle1, long kernel1, long user1)
    {
        double total = (kernel1 - kernel0) + (user1 - user0);
        if (total <= 0)
        {
            return null;
        }
        return Math.Clamp(100 * (1 - (idle1 - idle0) / total), 0, 100);
    }

    /// <summary>
    /// GPU use like Task Manager shows it: per adapter and engine type, add up
    /// every process's share; the busiest engine is the GPU's use. Instances are
    /// named "pid_1234_luid_0x..._0x..._phys_0_eng_0_engtype_3D".
    /// </summary>
    public static double GpuPercent(IEnumerable<(string Instance, double Value)> engines)
    {
        var sums = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (instance, value) in engines)
        {
            if (!double.IsFinite(value) || value <= 0)
            {
                continue;
            }
            int luid = instance.IndexOf("luid_", StringComparison.Ordinal);
            int type = instance.IndexOf("engtype_", StringComparison.Ordinal);
            int phys = instance.IndexOf("_phys_", StringComparison.Ordinal);
            if (luid < 0 || type < 0 || phys < luid)
            {
                continue;
            }
            // One key per adapter and engine type ("luid_..._engtype_3D").
            string key = instance[luid..phys] + instance[type..];
            sums[key] = sums.GetValueOrDefault(key) + value;
        }
        return sums.Count == 0 ? 0 : Math.Clamp(sums.Values.Max(), 0, 100);
    }

    /// <summary>"0 B/s", "820 KB/s", "12.4 MB/s" (1 KB = 1024 bytes, like Windows).</summary>
    public static string FormatRate(double? bytesPerSecond)
    {
        if (bytesPerSecond is not { } b || !double.IsFinite(b))
        {
            return "–";
        }
        b = Math.Max(0, b);
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
        int u = 0;
        while (b >= 1000 && u < units.Length - 1)
        {
            b /= 1024;
            u++;
        }
        string number = u == 0 || b >= 100 ? b.ToString("0", CultureInfo.CurrentCulture) : b.ToString("0.#", CultureInfo.CurrentCulture);
        return $"{number} {units[u]}";
    }

    public static string FormatPercent(double? percent) =>
        percent is { } p && double.IsFinite(p) ? $"{Math.Round(Math.Clamp(p, 0, 100))}%" : "–";
}
