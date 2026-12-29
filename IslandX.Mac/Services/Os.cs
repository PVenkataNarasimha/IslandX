using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using IslandX.Core;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("macos")]

namespace IslandX.Linux.Services;

/// <summary>What the shared screens ask of the system they run on: this is the Mac's.</summary>
static partial class Os
{
    public const string Name = "macOS";

    /// <summary>What its users call their computer.</summary>
    public const string Computer = "Mac";

    /// <summary>The command that opens a file, folder or page in the user's app for it.</summary>
    public const string Opener = "/usr/bin/open";

    /// <summary>macOS shows the networks around only to apps that may know where the Mac is.</summary>
    public static bool ListsNetworks => false;

    /// <summary>macOS lets no app see another one's notifications.</summary>
    public static bool ReadsNotifications => false;

    /// <summary>Finder has no menu that IslandX could add to.</summary>
    public static bool HasFilesScripts => false;

    /// <summary>macOS shows its own message for the brightness; devices are read when the Controls page opens.</summary>
    public static bool TellsDevices => false;

    /// <summary>Spotify and Music tell what they play; web browsers don't.</summary>
    public static bool FollowsBrowsers => false;

    /// <summary>macOS tells which app is in front; nothing to set up.</summary>
    public static bool TellsFrontApp => true;

    /// <summary>What Settings adds about telling websites apart.</summary>
    public const string TitlesHint = " For websites, allow IslandX in System Settings > Privacy & Security > Accessibility.";

    /// <summary>For the line in the log.</summary>
    public static string Desktop => $"macOS {Environment.OSVersion.Version} ({RuntimeInformation.ProcessArchitecture})";

    public static bool IsMetric() => RegionInfo.CurrentRegion.IsMetric;

    /// <param name="page">wifi or bluetooth</param>
    public static void OpenSettings(string page) =>
        Command.Open(Opener, page == "bluetooth" ? "x-apple.systempreferences:com.apple.BluetoothSettings" : "x-apple.systempreferences:com.apple.wifi-settings-extension");

    /// <summary>What a release has to install here, if anything.</summary>
    public static ReleaseAsset? Package(ReleaseInfo release) => release.Dmg(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64");

    /// <summary>From Avalonia's units to those of a window's place: the same here, also on a sharper screen.</summary>
    public static double PlacingScale(Window window, Screen screen) => window.DesktopScaling;

    /// <summary>What pictures and text used outside .NET stays reserved for IslandX until this.</summary>
    public static void GiveMemoryBack() => malloc_zone_pressure_relief(0, 0);

    [LibraryImport("/usr/lib/libSystem.B.dylib")]
    private static partial nint malloc_zone_pressure_relief(nint zone, nint goal);

    /// <summary>Why IslandX can't start here, or null.</summary>
    public static string? Missing() => null;

    public static AppBuilder Use(AppBuilder app) => app
        .UseAvaloniaNative()
        // As on the other systems: a small window that rarely changes needs no graphics driver in memory.
        .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] })
        .With(new MacOSPlatformOptions { ShowInDock = false, DisableDefaultApplicationMenuItems = true });

    // The battery, from macOS's list of power sources

    public static BatteryState Battery()
    {
        nint info = IOPSCopyPowerSourcesInfo(), list = IOPSCopyPowerSourcesList(info);
        try
        {
            using var pool = new ObjC.Pool();
            foreach (nint source in ObjC.Items(list))
            {
                nint d = IOPSGetPowerSourceDescription(info, source);
                if (CF.Text(d, "Type") == "InternalBattery" && CF.Number(d, "Current Capacity") is { } now && CF.Number(d, "Max Capacity") is { } full and > 0)
                {
                    bool saver = ObjC.Is(ObjC.Call(ObjC.Class("NSProcessInfo"), "processInfo"), "isLowPowerModeEnabled");
                    long minutes = CF.Number(d, "Time to Empty") ?? -1;
                    return new(true, CF.Text(d, "Power Source State") == "AC Power", CF.Flag(d, "Is Charging"), saver, (int)Math.Round(100.0 * now / full), minutes > 0 ? (int)minutes * 60 : -1);
                }
            }
            return BatteryState.None;
        }
        finally
        {
            CF.Release(list);
            CF.Release(info);
        }
    }

    const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";

    [LibraryImport(IOKit)]
    private static partial nint IOPSCopyPowerSourcesInfo();

    [LibraryImport(IOKit)]
    private static partial nint IOPSCopyPowerSourcesList(nint info);

    [LibraryImport(IOKit)]
    private static partial nint IOPSGetPowerSourceDescription(nint info, nint source);
}
