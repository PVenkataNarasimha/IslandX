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
    public static bool AnimationsEnabled() => IsOn("org.gnome.desktop.interface", "enable-animations");

    /// <summary>The desktop's short message sound, unless the user doesn't want to be disturbed.</summary>
    public static void Ding() => Task.Run(() =>
    {
        const string Sound = "/usr/share/sounds/freedesktop/stereo/message-new-instant.oga";
        if (!File.Exists(Sound) || !IsOn("org.gnome.desktop.notifications", "show-banners"))
        {
            return;
        }
        try
        {
            using var p = Process.Start("paplay", [Sound]);
            p.WaitForExit(10_000);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Console.Error.WriteLine($"IslandX: no sound ({e.Message}).");
        }
    });

    static bool IsOn(string group, string key)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("gsettings", ["get", group, key]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            string answer = p.StandardOutput.ReadToEnd();
            return !answer.Contains("false", StringComparison.Ordinal);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true; // Not GNOME.
        }
    }
}

/// <summary>The user's own folders, which can have another name or place in another language.</summary>
static class UserFolders
{
    /// <summary>Null when there is none.</summary>
    /// <param name="name">PICTURES or DOWNLOAD, as xdg-user-dir knows them.</param>
    public static async Task<string?> FindAsync(string name)
    {
        string path = (await Command.RunAsync("xdg-user-dir", name)).Output.Trim();
        // It answers with the home folder when that one is switched off.
        return Directory.Exists(path) && path.TrimEnd('/') != Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ? path : null;
    }
}
