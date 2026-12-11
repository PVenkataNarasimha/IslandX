using System.Reflection;
using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>Whether IslandX runs from its installed MSIX package (with package identity) or from a plain folder.</summary>
public static class AppPackage
{
    const int APPMODEL_ERROR_NO_PACKAGE = 15700;

    public static bool IsPackaged { get; } = Check();

    static bool Check()
    {
        int length = 0;
        return GetCurrentPackageFullName(ref length, null) != APPMODEL_ERROR_NO_PACKAGE;
    }

    /// <summary>The installed package's name, publisher and version; null when not running from the package.</summary>
    public static (string Name, string Publisher, Version Version)? Identity()
    {
        if (!IsPackaged)
        {
            return null;
        }
        var id = Windows.ApplicationModel.Package.Current.Id;
        return (id.Name, id.Publisher, new Version(id.Version.Major, id.Version.Minor, id.Version.Build, id.Version.Revision));
    }

    /// <summary>The installed package's full name ("IslandX_0.18.1.0_x64__fqzd5k541yzg0"); null when not packaged.</summary>
    public static string? FullName() => IsPackaged ? Windows.ApplicationModel.Package.Current.Id.FullName : null;

    /// <summary>The running version: the package's when installed, else the build's.</summary>
    public static Version CurrentVersion() =>
        Identity()?.Version ?? Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0, 0);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFullName(ref int length, char[]? name);
}
