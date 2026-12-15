using System.Diagnostics;

namespace IslandX.Linux.Services;

/// <summary>Starts IslandX at login, the way GNOME and the other desktops do it: a file in ~/.config/autostart.</summary>
static class Autostart
{
    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "islandx.desktop"); // ~/.config, or XDG_CONFIG_HOME.

    public static bool IsEnabled => File.Exists(FilePath);

    /// <summary>Null when it worked, else why not.</summary>
    public static string? SetEnabled(bool on)
    {
        try
        {
            if (!on)
            {
                File.Delete(FilePath);
                return null;
            }
            // The installed command survives updates; a build run from its folder is started by its path.
            string command = File.Exists("/usr/bin/islandx") ? "islandx" : $"\"{Environment.ProcessPath}\"";
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, $"[Desktop Entry]\nType=Application\nName=IslandX\nComment=A dynamic island at the top of the screen\nExec={command}\nIcon=islandx\nTerminal=false\nX-GNOME-Autostart-enabled=true\n");
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}

static class DesktopSettings
{
    /// <summary>False when the user turned animations off (GNOME: Settings > Accessibility > Seeing > Reduced motion).</summary>
    public static bool AnimationsEnabled()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("gsettings", ["get", "org.gnome.desktop.interface", "enable-animations"]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            string answer = p.StandardOutput.ReadToEnd();
            return !answer.Contains("false", StringComparison.Ordinal);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true; // Not GNOME.
        }
    }
}
