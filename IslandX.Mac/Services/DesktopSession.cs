using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// What IslandX asks macOS: keep a notification, how long the keyboard and mouse have been still, whether the
/// screen is locked, and show a file in its folder.
/// </summary>
sealed partial class DesktopSession
{
    /// <summary>Puts a notification in macOS's list. A click on it there can't be told to IslandX.</summary>
    public Task NotifyAsync(string title, string text, Action clicked) =>
        AppleScript.RunAsync("on run a\ndisplay notification (item 2 of a) with title (item 1 of a)\nend run", title, text);

    /// <summary>Time since the last key or mouse move.</summary>
    public Task<TimeSpan?> IdleAsync()
    {
        const int WholeSession = 0;
        return Task.FromResult<TimeSpan?>(TimeSpan.FromSeconds(Math.Max(0, CGEventSourceSecondsSinceLastEventType(WholeSession, uint.MaxValue))));
    }

    public Task<bool> IsLockedAsync()
    {
        nint session = CGSessionCopyCurrentDictionary();
        bool locked = session != 0 && CF.Flag(session, "CGSSessionScreenIsLocked");
        CF.Release(session);
        return Task.FromResult(locked);
    }

    /// <summary>Runs <paramref name="changed"/> when the screen is locked (true) or unlocked (false).</summary>
    public Task WatchLockAsync(Action<bool> changed)
    {
        CF.Listen("com.apple.screenIsLocked", () => changed(true));
        CF.Listen("com.apple.screenIsUnlocked", () => changed(false));
        return Task.CompletedTask;
    }

    /// <summary>Opens the file's folder with the file selected. It never runs the file.</summary>
    public void ShowInFolder(string path) => Command.Open(Os.Opener, "-R", path);

    const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    [LibraryImport(CoreGraphics)]
    private static partial nint CGSessionCopyCurrentDictionary();

    [LibraryImport(CoreGraphics)]
    private static partial double CGEventSourceSecondsSinceLastEventType(int source, uint type);
}

/// <summary>Starts IslandX at login: a file in ~/Library/LaunchAgents, listed in macOS's settings under Login Items.</summary>
static class Autostart
{
    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", "io.github.islandx.plist");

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
            string program = Environment.ProcessPath!;
            if (program.Contains("/AppTranslocation/", StringComparison.Ordinal) || program.StartsWith("/Volumes/", StringComparison.Ordinal))
            {
                return "move IslandX to the Applications folder first, and open it from there.";
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, MacStatus.LaunchAgent("io.github.islandx", program));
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
    // macOS's own pop-ups stay: no app may take their place.
    public static bool BannersOn() => true;
    public static bool TakeBanners() => false;
    public static void GiveBannersBack() { }

    /// <summary>False when the user turned movement off (System Settings > Accessibility > Display > Reduce motion).</summary>
    public static bool AnimationsEnabled() => !ObjC.Is(ObjC.Call(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "accessibilityDisplayShouldReduceMotion");

    public static void Ding() => Command.Open("/usr/bin/afplay", "/System/Library/Sounds/Glass.aiff");
}

/// <summary>The user's own folders.</summary>
static partial class UserFolders
{
    static string Home(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);

    public static Task<string?> DownloadsAsync() => Task.FromResult(Existing(Home("Downloads")));

    /// <summary>The desktop, unless the user chose another place for them (Cmd+Shift+5, Options).</summary>
    public static async Task<string?> ScreenshotsAsync()
    {
        string chosen = (await Command.RunAsync("/usr/bin/defaults", "read", "com.apple.screencapture", "location")).Output.Trim();
        return Existing(chosen.StartsWith("~/", StringComparison.Ordinal) ? Home(chosen[2..]) : chosen) ?? Existing(Home("Desktop"));
    }

    static string? Existing(string path) => Directory.Exists(path) ? path : null;

    /// <summary>macOS marks its screenshots; any other picture saved on the desktop isn't one.</summary>
    public static bool IsScreenshot(string path) => GetExtendedAttribute(path, "com.apple.metadata:kMDItemIsScreenCapture", 0, 0, 0, 0) > 0;

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "getxattr", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetExtendedAttribute(string path, string name, nint value, nint size, uint position, int options);
}

/// <summary>
/// Notices copies. macOS doesn't tell, so a counter it keeps is compared twice a second, only while the user
/// wants it. What password managers mark as secret is left out here already.
/// </summary>
static class ClipboardWatch
{
    static readonly string[] Secret = ["org.nspasteboard.ConcealedType", "org.nspasteboard.TransientType"];

    /// <summary>Runs <paramref name="copied"/> on the UI thread after every copy.</summary>
    public static void Start(Action copied)
    {
        nint last = Count();
        Avalonia.Threading.DispatcherTimer.Run(() =>
        {
            nint now = Count();
            if (now != last)
            {
                last = now;
                if (!IsSecret())
                {
                    copied();
                }
            }
            return true;
        }, TimeSpan.FromMilliseconds(500), Avalonia.Threading.DispatcherPriority.Background);
    }

    static nint Board => ObjC.Call(ObjC.Class("NSPasteboard"), "generalPasteboard");

    static nint Count()
    {
        using var pool = new ObjC.Pool();
        return ObjC.Call(Board, "changeCount");
    }

    static bool IsSecret()
    {
        using var pool = new ObjC.Pool();
        return ObjC.Items(ObjC.Call(Board, "types")).Select(ObjC.Text).Any(Secret.Contains);
    }
}

/// <summary>The text selected in the app in front, for a new note. Only when the user lets IslandX under Accessibility.</summary>
static partial class SelectedText
{
    public const int MaxLength = 10_000;

    public static void Watch() { }

    /// <summary>"" when nothing is selected, or macOS doesn't let IslandX see it.</summary>
    public static Task<string> ReadAsync() => Task.Run(() =>
    {
        if (AXIsProcessTrusted() == 0)
        {
            return "";
        }
        using var pool = new ObjC.Pool();
        nint all = AXUIElementCreateSystemWide(), focused = 0, text = 0;
        try
        {
            return AXUIElementCopyAttributeValue(all, ObjC.String("AXFocusedUIElement"), out focused) == 0
                && AXUIElementCopyAttributeValue(focused, ObjC.String("AXSelectedText"), out text) == 0
                && ObjC.Text(text) is var selected ? selected[..Math.Min(selected.Length, MaxLength)] : "";
        }
        finally
        {
            CF.Release(text);
            CF.Release(focused);
            CF.Release(all);
        }
    });

    const string Library = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    [LibraryImport(Library)]
    private static partial byte AXIsProcessTrusted();

    [LibraryImport(Library)]
    private static partial nint AXUIElementCreateSystemWide();

    [LibraryImport(Library)]
    private static partial int AXUIElementCopyAttributeValue(nint element, nint name, out nint value);
}

/// <summary>macOS has no way to see other apps' notifications: the page for them isn't shown.</summary>
sealed class NotificationListener : IDisposable
{
    public sealed record Arrival(NotificationRecord Record, bool PopsUp);

    public event Action<Arrival>? Arrived { add { } remove { } }

    public static Task<(NotificationListener? Listener, string? Error)> StartAsync() =>
        Task.FromResult<(NotificationListener?, string?)>((null, "macOS lets no app see other apps' notifications."));

    public void Dispose() { }
}
