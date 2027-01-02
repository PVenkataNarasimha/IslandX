using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>A rectangle in physical pixels (virtual-screen coordinates).</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <param name="Device">GDI device name such as \\.\DISPLAY1, stable while the display stays connected.</param>
/// <param name="Name">What Windows' Display settings calls it, e.g. "HP 24mh" or "Built-in display".</param>
/// <param name="Work">Without the taskbar.</param>
/// <param name="Scale">Display scale: 1.0 = 100 %, 1.25 = 125 %...</param>
/// <param name="RefreshHz">0 when Windows doesn't report it.</param>
public sealed record DisplayMonitor(
    IntPtr Handle, string Device, string Name, PixelRect Bounds, PixelRect Work, double Scale, int RefreshHz, bool IsPrimary)
{
    /// <summary>"Built-in display - 1920 x 1080, 144 Hz, 125 % (primary)"</summary>
    public string Label =>
        $"{Name} - {Bounds.Width} x {Bounds.Height}{(RefreshHz > 1 ? $", {RefreshHz} Hz" : "")}, {Scale * 100:0} %{(IsPrimary ? " (primary)" : "")}";
}

/// <summary>Lists the connected displays with the Win32 monitor and display configuration APIs.</summary>
public static class DisplayMonitors
{
    public static IReadOnlyList<DisplayMonitor> Enumerate()
    {
        var handles = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            handles.Add(handle);
            return true;
        }, IntPtr.Zero);
        var details = DisplayDetails();
        var list = new List<DisplayMonitor>();
        foreach (var handle in handles)
        {
            if (Describe(handle, details, list.Count + 1) is { } m)
            {
                list.Add(m);
            }
        }
        return list;
    }

    public static DisplayMonitor Primary() =>
        Describe(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY), DisplayDetails(), 1)
        ?? throw new InvalidOperationException("Windows reported no primary display.");

    /// <summary>The display a window is on, or null if it is on none.</summary>
    public static DisplayMonitor? FromWindow(IntPtr hwnd)
    {
        IntPtr handle = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONULL);
        return handle == IntPtr.Zero ? null : Describe(handle, DisplayDetails(), 1);
    }

    /// <summary>The display at (or nearest to) a point; <paramref name="known"/> when it is that one still, which costs nothing.</summary>
    public static DisplayMonitor? At(int x, int y, DisplayMonitor? known)
    {
        IntPtr handle = MonitorFromPoint(new(x, y), MONITOR_DEFAULTTONEAREST);
        return handle == known?.Handle ? known : Describe(handle, DisplayDetails(), 1);
    }

    /// <summary>
    /// The display named by the setting: "primary", "active" (the display of
    /// <paramref name="activeWindow"/>) or a device name. Falls back to the
    /// primary display when that one is unavailable.
    /// </summary>
    public static DisplayMonitor Resolve(string setting, IntPtr activeWindow = default)
    {
        if (string.Equals(setting, "active", StringComparison.OrdinalIgnoreCase))
        {
            if (activeWindow != IntPtr.Zero && FromWindow(activeWindow) is { } m)
            {
                return m;
            }
        }
        else if (!string.Equals(setting, "primary", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var m in Enumerate())
            {
                if (string.Equals(m.Device, setting, StringComparison.OrdinalIgnoreCase))
                {
                    return m;
                }
            }
        }
        return Primary();
    }

    static DisplayMonitor? Describe(IntPtr handle, Dictionary<string, (string Name, int Hz)> details, int number)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(handle, ref info))
        {
            return null;
        }
        double scale = GetDpiForMonitor(handle, MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 ? dpi / 96.0 : 1.0;
        details.TryGetValue(info.szDevice.ToLowerInvariant(), out var d);
        string name = string.IsNullOrEmpty(d.Name) ? $"Display {number}" : d.Name;
        return new DisplayMonitor(handle, info.szDevice, name, info.rcMonitor.ToPixelRect(), info.rcWork.ToPixelRect(), scale, d.Hz,
            (info.dwFlags & MONITORINFOF_PRIMARY) != 0);
    }

    /// <summary>
    /// Friendly names and refresh rates by GDI device name, from the Display
    /// Configuration API (the names Windows shows in Display settings). Ported
    /// from the C++ version's monitors.cpp. Empty if the API fails.
    /// </summary>
    static Dictionary<string, (string Name, int Hz)> DisplayDetails()
    {
        var result = new Dictionary<string, (string, int)>();
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0)
        {
            return result;
        }
        var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
        {
            return result;
        }
        for (int i = 0; i < pathCount; i++)
        {
            var path = paths[i];
            var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            source.header.size = Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
            source.header.adapterId = path.sourceAdapterId;
            source.header.id = path.sourceId;
            if (DisplayConfigGetDeviceInfo(ref source) != 0)
            {
                continue;
            }
            var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            target.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            target.header.size = Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
            target.header.adapterId = path.targetAdapterId;
            target.header.id = path.targetId;
            string name = DisplayConfigGetDeviceInfo(ref target) == 0 ? target.monitorFriendlyDeviceName : "";
            if (path.outputTechnology is OUTPUT_INTERNAL or OUTPUT_DISPLAYPORT_EMBEDDED or OUTPUT_UDI_EMBEDDED)
            {
                name = "Built-in display";
            }
            int hz = path.refreshDenominator != 0
                ? (int)Math.Round((double)path.refreshNumerator / path.refreshDenominator)
                : 0;
            result[source.viewGdiDeviceName.ToLowerInvariant()] = (name, hz);
        }
        return result;
    }

    // Win32 interop

    const uint MONITOR_DEFAULTTONULL = 0;
    const uint MONITOR_DEFAULTTOPRIMARY = 1;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const uint MONITORINFOF_PRIMARY = 1;
    const int MDT_EFFECTIVE_DPI = 0;
    const uint QDC_ONLY_ACTIVE_PATHS = 2;
    const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
    const uint OUTPUT_INTERNAL = 0x80000000;
    const uint OUTPUT_DISPLAYPORT_EMBEDDED = 11;
    const uint OUTPUT_UDI_EMBEDDED = 13;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly PixelRect ToPixelRect() => new(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    /// <summary>DISPLAYCONFIG_PATH_INFO flattened (source info, target info, flags): 72 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_PATH_INFO
    {
        public LUID sourceAdapterId;
        public uint sourceId;
        public uint sourceModeInfoIdx;
        public uint sourceStatusFlags;
        public LUID targetAdapterId;
        public uint targetId;
        public uint targetModeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public uint refreshNumerator;
        public uint refreshDenominator;
        public uint scanLineOrdering;
        public int targetAvailable;
        public uint targetStatusFlags;
        public uint flags;
    }

    /// <summary>Only its size matters here: 64 bytes.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    struct DISPLAYCONFIG_MODE_INFO
    {
        public uint infoType;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public int type;
        public int size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string monitorDevicePath;
    }

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromPoint(System.Drawing.Point pt, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DISPLAYCONFIG_PATH_INFO[] paths,
        ref uint modeCount, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr topologyId);

    [DllImport("user32.dll")]
    static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME info);

    [DllImport("user32.dll")]
    static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME info);
}
