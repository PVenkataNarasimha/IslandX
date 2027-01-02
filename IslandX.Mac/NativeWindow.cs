using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// The few calls for the island's window that Avalonia has no API for: its place above other windows, which
/// part of it takes the mouse, and taking and letting go of the keyboard.
/// </summary>
sealed class NativeWindow : IDisposable
{
    /// <summary>Of the menu bar's own icons and their menus' start: above every normal and floating window.</summary>
    const nint StatusLevel = 25;

    const nint OnEverySpace = 1, StaysInPlace = 16, NotInWindowCycle = 64;
    const nint MouseMoved = 1 << 5, MouseDragged = 1 << 6;

    /// <summary>Only while the mouse is on the island: macOS drops a move when another app comes to the front just then.</summary>
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(100) };

    IslandWindow? _island;
    nint _window, _elsewhere, _here, _before;
    Rect _input;
    bool? _through;

    public NativeWindow() => _watch.Tick += (_, _) => Look();

    /// <summary><see cref="Look"/> notices when the mouse leaves the island.</summary>
    public static bool MissesLeaving => false;

    /// <summary>Before it opens.</summary>
    public static void Prepare(Window island) => island.Topmost = true;

    /// <summary>It opened: the calls below are for this window from now on.</summary>
    public void Open(IslandWindow island)
    {
        _island = island;
        _window = (island.TryGetPlatformHandle() as IMacOSTopLevelPlatformHandle)?.NSWindow ?? 0;
        ObjC.Call(_window, "setLevel:", StatusLevel);
        ObjC.Call(_window, "setCollectionBehavior:", OnEverySpace | StaysInPlace | NotInWindowCycle);
        ObjC.Call(_window, "setHasShadow:", 0); // The pill draws its own.
        // A window either takes every click or none. So it takes none until the mouse is on the island. The first
        // tells about the mouse over other apps, the second over IslandX itself; neither needs a permission.
        nint look = ObjC.Block(_ => Look());
        _elsewhere = ObjC.Call(ObjC.Class("NSEvent"), "addGlobalMonitorForEventsMatchingMask:handler:", MouseMoved | MouseDragged, look);
        _here = ObjC.Call(ObjC.Class("NSEvent"), "addLocalMonitorForEventsMatchingMask:handler:", MouseMoved | MouseDragged, look);
        ObjC.Call(_elsewhere, "retain");
        ObjC.Call(_here, "retain");
        Workspace.Listen("NSWorkspaceDidActivateApplicationNotification", Remember);
        Remember();
    }

    /// <summary>Only this part of the window takes the mouse; clicks elsewhere go to the window below.</summary>
    public void SetInput(Rect part)
    {
        _input = part;
        Look();
    }

    void Look()
    {
        if (_window == 0 || _island is null || (_through == false && ObjC.Call(ObjC.Class("NSEvent"), "pressedMouseButtons") != 0))
        {
            return; // While it is dragged, the mouse may be a little ahead of it.
        }
        var mouse = ObjC.Point(_window, "mouseLocationOutsideOfEventStream"); // From the window's bottom left.
        bool through = !_input.Contains(new Point(mouse.X, _island.ClientSize.Height - mouse.Y));
        if (through == _through)
        {
            return;
        }
        _through = through;
        ObjC.Call(_window, "setIgnoresMouseEvents:", through ? 1 : 0);
        _watch.IsEnabled = !through;
        // Later, not in the middle of what changed the island's size.
        Dispatcher.UIThread.Post(() =>
        {
            if (_through == true) _island.MouseLeft(); else _island.MouseCame();
        });
    }

    /// <summary>
    /// Remembers the app in front, each time another one comes there. Not only when the island takes the keyboard:
    /// a click on the island puts IslandX in front before it is told about the click.
    /// </summary>
    void Remember()
    {
        nint front = ObjC.Call(Workspace.Shared, "frontmostApplication");
        if (front != 0 && (int)ObjC.Call(front, "processIdentifier") != Environment.ProcessId)
        {
            ObjC.Call(front, "retain");
            ObjC.Call(_before, "release");
            _before = front;
        }
    }

    /// <summary>Where the mouse is now, on the whole desktop. macOS counts up from the bottom of the main screen.</summary>
    public PixelPoint Mouse()
    {
        var mouse = ObjC.Point(ObjC.Class("NSEvent"), "mouseLocation");
        return new((int)Math.Round(mouse.X), (int)Math.Round((_island?.Screens.Primary?.Bounds.Height ?? 0) - mouse.Y));
    }

    /// <summary>For typing in the dashboard.</summary>
    public void TakeKeyboard() => ToFront(_island);

    /// <summary>Brings a window of IslandX to the front, with the keyboard.</summary>
    public void ToFront(Window? window) => window?.Activate();

    /// <summary>The app that was in front takes the keyboard again, so the user can type on there.</summary>
    public void ReleaseKeyboard()
    {
        // macOS lets an app come to the front only when the one there makes way for it.
        ObjC.Call(ObjC.Call(ObjC.Class("NSApplication"), "sharedApplication"), "yieldActivationToApplication:", _before);
        ObjC.Call(_before, "activateFromApplication:options:", ObjC.Call(ObjC.Class("NSRunningApplication"), "currentApplication"), 0);
    }

    public void Dispose()
    {
        _watch.Stop();
        foreach (nint monitor in new[] { _elsewhere, _here })
        {
            if (monitor != 0)
            {
                ObjC.Call(ObjC.Class("NSEvent"), "removeMonitor:", monitor);
            }
        }
        (_elsewhere, _here) = (0, 0);
    }
}
