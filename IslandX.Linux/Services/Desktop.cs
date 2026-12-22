using System.Diagnostics;

namespace IslandX.Linux.Services;

/// <summary>Starts IslandX at login, the way GNOME and the other desktops do it: a file in ~/.config/autostart.</summary>
static class Autostart
{
    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "islandx.desktop"); // ~/.config, or XDG_CONFIG_HOME.

    public static bool IsEnabled => File.Exists(FilePath);

    /// <summary>The installed command survives updates; a build run from its folder is started by its path.</summary>
    public static string StartCommand => File.Exists("/usr/bin/islandx") ? "islandx" : $"\"{Environment.ProcessPath}\"";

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
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, $"[Desktop Entry]\nType=Application\nName=IslandX\nComment=A dynamic island at the top of the screen\nExec={StartCommand}\nIcon=islandx\nTerminal=false\nX-GNOME-Autostart-enabled=true\n");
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
    const string Notifications = "org.gnome.desktop.notifications", Banners = "show-banners";

    /// <summary>There while IslandX has Ubuntu's pop-ups switched off: after a crash the next start still knows to switch them on.</summary>
    static readonly string BannersTaken = Path.Combine(Core.SettingsStore.DefaultDirectory, "popups-off");

    /// <summary>False when the user doesn't want to be disturbed, or IslandX shows the pop-ups.</summary>
    public static bool BannersOn() => IsOn(Notifications, Banners);

    /// <summary>
    /// Switches Ubuntu's own pop-ups off, so the island can show them. False when the user switched them off
    /// before: then nobody should show them.
    /// </summary>
    public static bool TakeBanners()
    {
        if (File.Exists(BannersTaken))
        {
            return true;
        }
        if (!BannersOn())
        {
            return false;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(BannersTaken)!);
        File.WriteAllText(BannersTaken, "IslandX shows notifications and switches Ubuntu's own pop-ups on again when it closes.\n");
        SetBanners("false");
        return true;
    }

    /// <summary>Ubuntu's own pop-ups come back, if IslandX switched them off.</summary>
    public static void GiveBannersBack()
    {
        if (File.Exists(BannersTaken))
        {
            SetBanners("true");
            File.Delete(BannersTaken);
        }
    }

    static void SetBanners(string on)
    {
        try
        {
            using var p = Process.Start("gsettings", ["set", Notifications, Banners, on]);
            p.WaitForExit(3000);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Not GNOME.
        }
    }

    /// <summary>False when the user turned animations off (GNOME: Settings > Accessibility > Seeing > Reduced motion).</summary>
    public static bool AnimationsEnabled() => IsOn("org.gnome.desktop.interface", "enable-animations");

    /// <summary>The desktop's short message sound, unless the user doesn't want to be disturbed.</summary>
    public static void Ding() => Task.Run(() =>
    {
        const string Sound = "/usr/share/sounds/freedesktop/stereo/message-new-instant.oga";
        if (!File.Exists(Sound) || !(BannersOn() || File.Exists(BannersTaken)))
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
    public static Task<string?> DownloadsAsync() => FindAsync("DOWNLOAD");

    /// <summary>Where screenshots are saved. Null until the first one made that folder.</summary>
    public static async Task<string?> ScreenshotsAsync() =>
        await FindAsync("PICTURES") is { } pictures && Path.Combine(pictures, "Screenshots") is var shots && Directory.Exists(shots) ? shots : null;

    /// <summary>Ubuntu's folder has nothing else in it.</summary>
    public static bool IsScreenshot(string path) => true;

    static async Task<string?> FindAsync(string name)
    {
        string path = (await Command.RunAsync("xdg-user-dir", name)).Output.Trim();
        // It answers with the home folder when that one is switched off.
        return Directory.Exists(path) && path.TrimEnd('/') != Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ? path : null;
    }
}
