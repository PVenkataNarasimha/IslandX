using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>The Mac's apps: those in the Applications folders, and which of them run.</summary>
static class InstalledApps
{
    static readonly string[] Folders =
    [
        "/Applications", "/System/Applications", "/System/Library/CoreServices/Applications",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications"),
    ];

    /// <summary>Read each time it is asked for, not kept: off the UI thread.</summary>
    public static IReadOnlyList<SearchApp> Read()
    {
        var apps = new List<SearchApp> { new("Finder", "/System/Library/CoreServices/Finder.app") };
        foreach (string folder in Folders)
        {
            Add(folder, deeper: true);
        }
        return apps;

        void Add(string folder, bool deeper)
        {
            try
            {
                foreach (string path in Directory.EnumerateDirectories(folder))
                {
                    if (path.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    {
                        apps.Add(new(Path.GetFileNameWithoutExtension(path), path));
                    }
                    else if (deeper)
                    {
                        Add(path, deeper: false); // Utilities, or a maker's own folder.
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // No such folder: the next one.
            }
        }
    }

    public static void Start(string id) => Command.Open(Os.Opener, id);

    static nint Running(string bundleId) =>
        ObjC.Call(ObjC.Call(ObjC.Class("NSRunningApplication"), "runningApplicationsWithBundleIdentifier:", ObjC.String(bundleId)), "firstObject");

    public static bool IsRunning(string bundleId)
    {
        using var pool = new ObjC.Pool();
        return Running(bundleId) != 0;
    }

    /// <summary>"Google Chrome" for com.google.Chrome while it runs, else null.</summary>
    public static string? RunningName(string bundleId)
    {
        using var pool = new ObjC.Pool();
        return Running(bundleId) is not 0 and var app && ObjC.Text(ObjC.Call(app, "localizedName")) is { Length: > 0 } name ? name : null;
    }
}
