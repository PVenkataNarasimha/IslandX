using System.Management;
using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>A display whose brightness IslandX can change. Calls block: run them off the UI thread.</summary>
public sealed class BrightnessDisplay : IDisposable
{
    readonly Func<int, bool> _set;
    readonly Action? _dispose;

    internal BrightnessDisplay(string name, int percent, Func<int, bool> set, Action? dispose = null)
    {
        Name = name;
        Percent = Math.Clamp(percent, 0, 100);
        (_set, _dispose) = (set, dispose);
    }

    public string Name { get; }

    /// <summary>The last level read or set, 0..100.</summary>
    public int Percent { get; private set; }

    public bool Set(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        try
        {
            if (_set(percent))
            {
                Percent = percent;
                return true;
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            // The display went away or refused: keep the old level.
        }
        return false;
    }

    public void Dispose() => _dispose?.Invoke();
}

/// <summary>
/// Finds displays with adjustable brightness: the laptop's built-in screen
/// through WMI (WmiMonitorBrightness), external monitors through DDC/CI
/// (dxva2), when the monitor supports it and has DDC/CI turned on in its menu.
/// TVs and many monitors don't: they are left out rather than shown with a
/// slider that does nothing. Slow (DDC/CI takes tens of ms per call): call
/// <see cref="Find"/> on a background thread.
/// </summary>
public static class Brightness
{
    public static List<BrightnessDisplay> Find() => FindAll().Adjustable;

    /// <summary>Adjustable displays, and the names of connected displays whose brightness apps can't change.</summary>
    public static (List<BrightnessDisplay> Adjustable, List<string> Fixed) FindAll()
    {
        var list = new List<BrightnessDisplay>();
        var unsupported = new List<string>();
        FindBuiltIn(list);
        bool builtIn = list.Count > 0;
        foreach (var monitor in DisplayMonitors.Enumerate())
        {
            int before = list.Count;
            FindDdc(monitor, list);
            // The built-in panel never answers DDC/CI: it is the WMI entry above.
            if (list.Count == before && !(builtIn && monitor.Name == "Built-in display"))
            {
                unsupported.Add(monitor.Name);
            }
        }
        return (list, unsupported);
    }

    static void FindBuiltIn(List<BrightnessDisplay> list)
    {
        try
        {
            using var levels = new ManagementObjectSearcher(@"root\WMI", "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
            foreach (ManagementObject level in levels.Get())
            {
                string instance = (string)level["InstanceName"];
                int current = Convert.ToInt32(level["CurrentBrightness"]);
                level.Dispose();
                ManagementObject? methods = null;
                using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"))
                {
                    foreach (ManagementObject m in search.Get())
                    {
                        if (methods is null && (string)m["InstanceName"] == instance)
                        {
                            methods = m;
                        }
                        else
                        {
                            m.Dispose();
                        }
                    }
                }
                if (methods is not null)
                {
                    var target = methods;
                    list.Add(new BrightnessDisplay("Built-in display", current,
                        p =>
                        {
                            target.InvokeMethod("WmiSetBrightness", [(uint)1, (byte)p]); // 1 s timeout, level.
                            return true;
                        },
                        target.Dispose));
                }
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            // No WMI brightness: a desktop PC, or the driver doesn't offer it.
        }
    }

    static void FindDdc(DisplayMonitor monitor, List<BrightnessDisplay> list)
    {
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor.Handle, out uint count) || count == 0)
        {
            return;
        }
        var physical = new PHYSICAL_MONITOR[count];
        if (!GetPhysicalMonitorsFromHMONITOR(monitor.Handle, count, physical))
        {
            return;
        }
        foreach (var pm in physical)
        {
            IntPtr handle = pm.hPhysicalMonitor;
            if (GetMonitorBrightness(handle, out uint min, out uint current, out uint max) && max > min)
            {
                int percent = (int)Math.Round((current - min) * 100.0 / (max - min));
                list.Add(new BrightnessDisplay(monitor.Name, percent,
                    p => SetMonitorBrightness(handle, (uint)Math.Round(min + p * (max - min) / 100.0)),
                    () => DestroyPhysicalMonitor(handle)));
            }
            else
            {
                DestroyPhysicalMonitor(handle); // No DDC/CI (or the built-in panel): not adjustable this way.
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool SetMonitorBrightness(IntPtr monitor, uint brightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool DestroyPhysicalMonitor(IntPtr monitor);
}
