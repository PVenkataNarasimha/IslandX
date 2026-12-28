using System.Globalization;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>The apps in Ubuntu's own app list: packages, snaps, Flatpaks and the user's own.</summary>
static class InstalledApps
{
    /// <summary>Read each time it is asked for, not kept: off the UI thread.</summary>
    public static IReadOnlyList<SearchApp> Read()
    {
        string language = CultureInfo.CurrentUICulture.Name.Replace('-', '_'), desktops = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        var apps = new List<SearchApp>();
        var seen = new HashSet<string>();
        foreach (string folder in DesktopApps.Folders())
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(folder, "*.desktop", SearchOption.AllDirectories))
                {
                    // The user's own file comes first, and hides the system's of the same name.
                    if (seen.Add(Path.GetRelativePath(folder, file).Replace('/', '-')) && DesktopEntry.AppName(File.ReadLines(file), language, desktops) is { } name)
                    {
                        apps.Add(new(name, file));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // No such folder, or a file that isn't ours: the next one.
            }
        }
        return apps;
    }

    public static void Start(string id) => Command.Open("gio", "launch", id);
}
