using System.Runtime.InteropServices;
using Avalonia.Threading;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>The app in front, by the name the user knows it by ("Slack", not "com.tinyspeck.slackmacgap"), and its window's title. Empty: none.</summary>
/// <param name="Id">Ubuntu's; always empty here.</param>
readonly record struct Front(string Id, string Name, string Title);

/// <summary>
/// Which app is in front: macOS tells every app that, without a permission. The title of a browser's window, to
/// tell websites apart, only when the user lets IslandX under Accessibility. macOS doesn't tell when a title
/// changes, so it is read every two seconds, only while websites are listed and a browser is in front.
/// </summary>
sealed class FrontApp
{
    /// <summary>It always works here; the others are Ubuntu's, for the shared page.</summary>
    public enum State { Working, Off, NeedsLogin, OldGnome, NotGnome }

    /// <summary>An app with an icon in the Dock, unlike the Dock itself, macOS's own questions, and IslandX.</summary>
    const nint Regular = 0;

    readonly DispatcherTimer _titles = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _watching;

    /// <summary>Another app came to the front, or its title changed.</summary>
    public event Action<Front>? Changed;

    public Front Current { get; private set; }

    /// <summary>Window titles, to tell websites apart: off unless asked for. Applied at the next <see cref="StartAsync"/>.</summary>
    public bool Titles { get; set; }

    public FrontApp(Machine _) => _titles.Tick += (_, _) => Read();

    /// <summary><see cref="Changed"/> follows from now on. On the UI thread.</summary>
    public Task<bool> StartAsync()
    {
        if (!_watching)
        {
            _watching = true;
            Workspace.Listen("NSWorkspaceDidActivateApplicationNotification", Read);
        }
        Read();
        return Task.FromResult(true);
    }

    void Read()
    {
        using var pool = new ObjC.Pool();
        nint app = ObjC.Call(Workspace.Shared, "frontmostApplication");
        string name = ObjC.Text(ObjC.Call(app, "localizedName"));
        if (name is "loginwindow" or "ScreenSaverEngine")
        {
            name = ""; // The screen is locked, or its saver runs: no app of the user's is in front.
        }
        else if (ObjC.Call(app, "activationPolicy") != Regular)
        {
            return; // The app behind is still the one the user is in.
        }
        bool browser = Titles && LinuxApps.IsBrowser(LinuxApps.Key(name));
        _titles.IsEnabled = browser;
        var front = new Front("", name, browser ? Accessibility.WindowTitle((int)ObjC.Call(app, "processIdentifier")) : "");
        if (front != Current)
        {
            Current = front;
            Changed?.Invoke(front);
        }
    }

    public async Task<State> ReadStateAsync()
    {
        await StartAsync();
        return State.Working;
    }

    /// <summary>Nothing to turn on.</summary>
    public Task<string?> EnableAsync() => Task.FromResult<string?>(null);
}

/// <summary>What macOS lets IslandX see in other apps' windows, once the user allows it under Accessibility.</summary>
static partial class Accessibility
{
    /// <summary>The text selected in the app in front; "" when nothing is, or IslandX may not see it.</summary>
    public static string SelectedText() => Follow(AXUIElementCreateSystemWide(), "AXFocusedUIElement", "AXSelectedText");

    /// <summary>The title of an app's window in front; "" when it has none, or IslandX may not see it.</summary>
    public static string WindowTitle(int process) => Follow(AXUIElementCreateApplication(process), "AXFocusedWindow", "AXTitle");

    /// <summary>A text of one of the element's own elements. The element is released.</summary>
    static string Follow(nint from, string to, string text)
    {
        nint element = 0, value = 0;
        using var pool = new ObjC.Pool();
        try
        {
            if (AXIsProcessTrusted() == 0)
            {
                return "";
            }
            AXUIElementSetMessagingTimeout(from, 0.5f); // The app may be busy; IslandX doesn't wait long.
            return AXUIElementCopyAttributeValue(from, ObjC.String(to), out element) == 0
                && AXUIElementCopyAttributeValue(element, ObjC.String(text), out value) == 0 ? ObjC.Text(value) : "";
        }
        finally
        {
            CF.Release(value);
            CF.Release(element);
            CF.Release(from);
        }
    }

    const string Library = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    [LibraryImport(Library)]
    private static partial byte AXIsProcessTrusted();

    [LibraryImport(Library)]
    private static partial nint AXUIElementCreateSystemWide();

    [LibraryImport(Library)]
    private static partial nint AXUIElementCreateApplication(int process);

    [LibraryImport(Library)]
    private static partial int AXUIElementSetMessagingTimeout(nint element, float seconds);

    [LibraryImport(Library)]
    private static partial int AXUIElementCopyAttributeValue(nint element, nint name, out nint value);
}

/// <summary>
/// Caps Lock; a Mac has no Num Lock. macOS tells of keys only to apps that may watch all of them, so its state is
/// read four times a second, only while this runs.
/// </summary>
sealed partial class LockKeys : IDisposable
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    bool _on;

    /// <summary>"Caps Lock", and whether it is on now.</summary>
    public event Action<string, bool>? Changed;

    public LockKeys() => _timer.Tick += (_, _) =>
    {
        if (IsOn != _on)
        {
            _on = !_on;
            Changed?.Invoke("Caps Lock", _on);
        }
    };

    public void Start()
    {
        if (!_timer.IsEnabled)
        {
            _on = IsOn; // The starting point.
            _timer.Start();
        }
    }

    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Stop();

    static bool IsOn
    {
        get
        {
            const int ThisSession = 0;
            const ulong CapsLock = 0x10000;
            return (CGEventSourceFlagsState(ThisSession) & CapsLock) != 0;
        }
    }

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial ulong CGEventSourceFlagsState(int source);
}

/// <summary>The screens' refresh rate and arrangement: not there yet on a Mac, so the Display tab isn't shown.</summary>
sealed class Displays
{
    const string Elsewhere = "Change it in macOS's settings.";

    public Task<DisplayState?> ReadAsync() => Task.FromResult<DisplayState?>(null);

    public Task<string?> ApplyAsync(DisplayState state, IReadOnlyList<DisplayPlacement> places) => Task.FromResult<string?>(Elsewhere);
}

/// <summary>macOS gives apps no switch for its Night Shift: not shown.</summary>
static class NightLight
{
    public static Task<bool?> IsOnAsync() => Task.FromResult<bool?>(null);

    public static Task<string?> SetAsync(bool on) => Task.FromResult<string?>("Change it in macOS's settings.");
}
