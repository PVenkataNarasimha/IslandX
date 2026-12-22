using System.IO;
using Microsoft.Win32;

namespace IslandX.App;

/// <summary>Whether Windows is in light or dark mode for apps (Settings > Personalization > Colors).</summary>
static class SystemTheme
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>True in light mode. Windows before the setting existed was light.</summary>
    public static bool IsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("AppsUseLightTheme") is not int v || v != 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
