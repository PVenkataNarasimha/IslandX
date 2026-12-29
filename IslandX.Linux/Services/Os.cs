using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using IslandX.Core;

// Linux only: X11, D-Bus and Linux's files throughout.
[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

namespace IslandX.Linux.Services;

/// <summary>What the shared screens ask of the system they run on: this is Ubuntu's; IslandX.Mac has its own.</summary>
static partial class Os
{
    public const string Name = "Ubuntu";

    /// <summary>What its users call their computer.</summary>
    public const string Computer = "PC";

    /// <summary>The command that opens a file, folder or page in the user's app for it.</summary>
    public const string Opener = "xdg-open";

    /// <summary>The Wi-Fi networks around can be listed and picked.</summary>
    public static bool ListsNetworks => true;

    /// <summary>An app may see other apps' notifications.</summary>
    public static bool ReadsNotifications => true;

    /// <summary>Files, the file manager, runs the user's scripts from its menu.</summary>
    public static bool HasFilesScripts => true;

    /// <summary>The system tells when the brightness changes or a Bluetooth device comes and goes.</summary>
    public static bool TellsDevices => true;

    /// <summary>Music in web browsers can be followed.</summary>
    public static bool FollowsBrowsers => true;

    /// <summary>Which app is in front: here only IslandX's GNOME extension can tell, and the user turns it on.</summary>
    public static bool TellsFrontApp => false;

    /// <summary>What Settings adds about telling websites apart.</summary>
    public const string TitlesHint = "";

    /// <summary>For the line in the log.</summary>
    public static string Desktop => $"{Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "?"} ({Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "?"})";

    public static BatteryState Battery() => LinuxBattery.Read(LinuxBattery.Folder);

    /// <summary>By the region for measurements, which .NET doesn't read.</summary>
    public static bool IsMetric() => LinuxRegion.IsMetric(Environment.GetEnvironmentVariable);

    /// <param name="page">wifi, bluetooth or display</param>
    public static void OpenSettings(string page) => Command.Open("gnome-control-center", page);

    /// <summary>What a release has to install here, if anything.</summary>
    public static ReleaseAsset? Package(ReleaseInfo release) => release.Deb;

    /// <summary>From Avalonia's units to those of a window's place and of <see cref="Screen.Bounds"/>.</summary>
    public static double PlacingScale(Window window, Screen screen) => screen.Scaling;

    /// <summary>What pictures and text used outside .NET stays reserved for IslandX until this.</summary>
    public static void GiveMemoryBack() => malloc_trim(0);

    [LibraryImport("libc.so.6")]
    private static partial int malloc_trim(nint keep);

    /// <summary>Why IslandX can't start here, or null.</summary>
    public static string? Missing() => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
        ? "IslandX needs an X11 display. On a Wayland desktop, install the xwayland package." : null;

    /// <summary>
    /// Always X11, also on a Wayland desktop (through XWayland): Wayland itself doesn't let an app
    /// choose its place on the screen or stay above other windows.
    /// </summary>
    public static AppBuilder Use(AppBuilder app) => app
        .UseX11()
        // A small window that rarely changes: drawing it with the processor costs little, and the graphics
        // driver's memory is never loaded. The Windows island does the same.
        .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] });
}
