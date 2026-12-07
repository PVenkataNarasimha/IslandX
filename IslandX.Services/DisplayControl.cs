using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>Windows' four projection modes (Win+P), as SetDisplayConfig topology values.</summary>
public enum Projection
{
    Unknown = 0,
    PcScreenOnly = 1,  // SDC_TOPOLOGY_INTERNAL
    Duplicate = 2,     // SDC_TOPOLOGY_CLONE
    Extend = 4,        // SDC_TOPOLOGY_EXTEND
    SecondScreenOnly = 8, // SDC_TOPOLOGY_EXTERNAL
}

/// <summary>A display's refresh rates at its current resolution.</summary>
public sealed record RefreshRates(string Device, string Name, int Current, IReadOnlyList<int> Available);

/// <summary>
/// Projection mode and refresh rate, through documented Win32 display APIs
/// (SetDisplayConfig, ChangeDisplaySettingsEx). Changes are read back before
/// they are reported as done. Calls take up to a second: run them off the UI thread.
/// </summary>
public static class DisplayControl
{
    /// <summary>The current projection mode, or Unknown.</summary>
    public static Projection CurrentProjection()
    {
        if (GetDisplayConfigBufferSizes(QDC_DATABASE_CURRENT, out uint paths, out uint modes) != 0)
        {
            return Projection.Unknown;
        }
        IntPtr pathBuffer = Marshal.AllocHGlobal((int)Math.Max(1, paths) * 72);
        IntPtr modeBuffer = Marshal.AllocHGlobal((int)Math.Max(1, modes) * 64);
        try
        {
            return QueryDisplayConfig(QDC_DATABASE_CURRENT, ref paths, pathBuffer, ref modes, modeBuffer, out uint topology) == 0
                ? (Projection)topology
                : Projection.Unknown;
        }
        finally
        {
            Marshal.FreeHGlobal(pathBuffer);
            Marshal.FreeHGlobal(modeBuffer);
        }
    }

    /// <summary>True when Windows says the mode can be applied now (a second display is connected).</summary>
    public static bool CanProject(Projection mode) =>
        mode != Projection.Unknown && SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_VALIDATE | (uint)mode) == 0;

    /// <summary>Applies the mode and reads it back. Returns false when Windows refused.</summary>
    public static bool SetProjection(Projection mode)
    {
        if (!CanProject(mode) || SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_APPLY | (uint)mode) != 0)
        {
            return false;
        }
        for (int i = 0; i < 10; i++) // Windows switches asynchronously: give it up to a second.
        {
            if (CurrentProjection() == mode)
            {
                return true;
            }
            Thread.Sleep(100);
        }
        return CurrentProjection() == mode;
    }

    /// <summary>Refresh rates of every active display at its current resolution and color depth.</summary>
    public static List<RefreshRates> Rates()
    {
        var list = new List<RefreshRates>();
        foreach (var monitor in DisplayMonitors.Enumerate())
        {
            var current = NewMode();
            if (!EnumDisplaySettings(monitor.Device, ENUM_CURRENT_SETTINGS, ref current))
            {
                continue;
            }
            var rates = new SortedSet<int>();
            var mode = NewMode();
            for (int i = 0; EnumDisplaySettings(monitor.Device, i, ref mode); i++)
            {
                if (mode.dmPelsWidth == current.dmPelsWidth && mode.dmPelsHeight == current.dmPelsHeight
                    && mode.dmBitsPerPel == current.dmBitsPerPel && mode.dmDisplayFrequency > 1)
                {
                    rates.Add((int)mode.dmDisplayFrequency);
                }
                mode = NewMode();
            }
            list.Add(new RefreshRates(monitor.Device, monitor.Name, (int)current.dmDisplayFrequency, [.. rates]));
        }
        return list;
    }

    /// <summary>Sets a display's refresh rate (kept after restart), then reads it back. Returns false when refused.</summary>
    public static bool SetRefreshRate(string device, int hz)
    {
        var mode = NewMode();
        if (!EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref mode))
        {
            return false;
        }
        mode.dmDisplayFrequency = (uint)hz;
        mode.dmFields = DM_DISPLAYFREQUENCY;
        if (ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, CDS_TEST, IntPtr.Zero) != DISP_CHANGE_SUCCESSFUL
            || ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero) != DISP_CHANGE_SUCCESSFUL)
        {
            return false;
        }
        var now = NewMode();
        return EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref now) && now.dmDisplayFrequency == hz;
    }

    static DEVMODE NewMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };

    const uint QDC_DATABASE_CURRENT = 0x4;
    const uint SDC_APPLY = 0x80;
    const uint SDC_VALIDATE = 0x40;
    const int ENUM_CURRENT_SETTINGS = -1;
    const uint DM_DISPLAYFREQUENCY = 0x400000;
    const uint CDS_UPDATEREGISTRY = 0x1;
    const uint CDS_TEST = 0x2;
    const int DISP_CHANGE_SUCCESSFUL = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll")]
    static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    static extern int QueryDisplayConfig(uint flags, ref uint pathCount, IntPtr paths, ref uint modeCount, IntPtr modes, out uint topology);

    [DllImport("user32.dll")]
    static extern int SetDisplayConfig(uint pathCount, IntPtr paths, uint modeCount, IntPtr modes, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE devMode, IntPtr hwnd, uint flags, IntPtr param);
}
