using System.Runtime.InteropServices;
using System.Text;

namespace IslandX.Services;

/// <summary>A device that is streaming, and the process streaming from it.</summary>
public sealed record SensorStream(string Device, string SymbolicLink, int ProcessId);

/// <summary>
/// Media Foundation's sensor activity monitor (mfidl.h, Windows 10 1809+): Windows calls back
/// with every process streaming from a camera whenever that changes. No polling.
/// </summary>
public sealed class SensorActivity : IDisposable
{
    readonly IMFSensorActivityMonitor _monitor;
    readonly Callback _callback;

    /// <summary>Everything streaming now. Raised on a Windows thread at every change.</summary>
    public event Action<IReadOnlyList<SensorStream>>? Report;

    /// <exception cref="COMException">Media Foundation refused (no camera service).</exception>
    public SensorActivity()
    {
        Marshal.ThrowExceptionForHR(MFStartup(MF_VERSION, MFSTARTUP_LITE));
        try
        {
            _callback = new Callback(this);
            Marshal.ThrowExceptionForHR(MFCreateSensorActivityMonitor(_callback, out _monitor));
            Marshal.ThrowExceptionForHR(_monitor.Start());
        }
        catch
        {
            MFShutdown();
            throw;
        }
    }

    void OnReport(IMFSensorActivitiesReport report)
    {
        var streams = new List<SensorStream>();
        if (report.GetCount(out uint count) == 0)
        {
            for (uint i = 0; i < count; i++)
            {
                if (report.GetActivityReport(i, out var device) != 0)
                {
                    continue;
                }
                string name = Read(device.GetFriendlyName), link = Read(device.GetSymbolicLink);
                if (device.GetProcessCount(out uint processes) == 0)
                {
                    for (uint p = 0; p < processes; p++)
                    {
                        if (device.GetProcessActivity(p, out var process) == 0
                            && process.GetStreamingState(out int streaming) == 0 && streaming != 0
                            && process.GetProcessId(out uint pid) == 0)
                        {
                            streams.Add(new SensorStream(name, link, (int)pid));
                        }
                    }
                }
            }
        }
        Report?.Invoke(streams);
    }

    delegate int TextGetter(StringBuilder text, uint capacity, out uint written);

    static string Read(TextGetter get)
    {
        var text = new StringBuilder(512);
        return get(text, (uint)text.Capacity, out _) == 0 ? text.ToString() : "";
    }

    public void Dispose()
    {
        _monitor.Stop();
        Marshal.ReleaseComObject(_monitor);
        MFShutdown();
    }

    [ComVisible(true)]
    sealed class Callback(SensorActivity owner) : IMFSensorActivitiesReportCallback
    {
        public int OnActivitiesReport(IMFSensorActivitiesReport report)
        {
            try
            {
                owner.OnReport(report);
            }
            catch (COMException)
            {
                // A report that went away mid-read: the next one follows.
            }
            return 0;
        }
    }

    const uint MF_VERSION = 0x00020070, MFSTARTUP_LITE = 1; // Lite: no sockets.

    [DllImport("mfplat.dll")]
    static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll")]
    static extern int MFShutdown();

    [DllImport("mfsensorgroup.dll")]
    static extern int MFCreateSensorActivityMonitor(IMFSensorActivitiesReportCallback callback, out IMFSensorActivityMonitor monitor);
}

[ComImport, Guid("39DC7F4A-B141-4719-813C-A7F46162A2B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSensorProcessActivity
{
    [PreserveSig] int GetProcessId(out uint pid);
    [PreserveSig] int GetStreamingState(out int streaming);
    [PreserveSig] int GetStreamingMode(out int mode);
    [PreserveSig] int GetReportTime(out long time);
}

[ComImport, Guid("3E8C4BE1-A8C2-4528-90DE-2851BDE5FEAD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSensorActivityReport
{
    [PreserveSig] int GetFriendlyName([MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, uint capacity, out uint written);
    [PreserveSig] int GetSymbolicLink([MarshalAs(UnmanagedType.LPWStr)] StringBuilder link, uint capacity, out uint written);
    [PreserveSig] int GetProcessCount(out uint count);
    [PreserveSig] int GetProcessActivity(uint index, out IMFSensorProcessActivity activity);
}

[ComImport, Guid("683F7A5E-4A19-43CD-B1A9-DBF4AB3F7777"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSensorActivitiesReport
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetActivityReport(uint index, out IMFSensorActivityReport report);
    [PreserveSig] int GetActivityReportByDeviceName([MarshalAs(UnmanagedType.LPWStr)] string link, out IMFSensorActivityReport report);
}

[ComImport, Guid("DE5072EE-DBE3-46DC-8A87-B6F631194751"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSensorActivitiesReportCallback
{
    [PreserveSig] int OnActivitiesReport(IMFSensorActivitiesReport report);
}

[ComImport, Guid("D0CEF145-B3F4-4340-A2E5-7A5080CA05CB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSensorActivityMonitor
{
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
}
