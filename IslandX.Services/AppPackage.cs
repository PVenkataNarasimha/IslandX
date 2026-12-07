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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFullName(ref int length, char[]? name);
}
