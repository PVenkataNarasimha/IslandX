using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;

namespace IslandX.Linux;

/// <summary>The few X11 calls for the island's window that Avalonia has no API for: which part of the window takes the mouse, and taking and letting go of the keyboard.</summary>
sealed partial class NativeWindow : IDisposable
{
    const int ShapeInput = 2, ShapeSet = 0, Unsorted = 0, RevertToPointerRoot = 1, ClientMessage = 33, InputOutput = 1;
    const nint SubstructureNotify = 1 << 19, SubstructureRedirect = 1 << 20, FromUser = 2, OverrideRedirect = 1 << 9;

    nint _display = XOpenDisplay(0);
    nint _nudge;
    bool _nudged;
    Window? _island;

    /// <summary>
    /// XWayland tells an X11 window that the mouse left it for a Wayland one only while the mouse sends steps.
    /// One that sends places, as in a virtual machine or with a tablet, leaves without a word.
    /// </summary>
    public static bool MissesLeaving => true;

    /// <summary>
    /// Before it opens. A dock, like a panel: GNOME keeps it above normal windows, on every workspace, out of
    /// Alt+Tab, and below fullscreen apps. Not Topmost as well: that would put it above fullscreen apps too.
    /// </summary>
    public static void Prepare(Window island) => X11Properties.SetNetWmWindowType(island, X11NetWmWindowType.Dock);

    /// <summary>It opened: the calls below are for this window from now on.</summary>
    public void Open(Window island) => _island = island;

    nint Handle(Window? window) => _display == 0 ? 0 : window?.TryGetPlatformHandle()?.Handle ?? 0;

    /// <summary>For typing in the dashboard.</summary>
    public void TakeKeyboard() => ToFront(_island);

    /// <summary>
    /// Asks the desktop to bring a window of IslandX to the front, with the keyboard, as a wish of the user and
    /// without a time. Window.Activate sends the time of the last key, not of a click; GNOME refuses what is older
    /// than the last click it saw itself.
    /// </summary>
    public void ToFront(Window? window)
    {
        if (Handle(window) is not (not 0 and var handle))
        {
            return;
        }
        var message = new XClientMessage
        {
            Type = ClientMessage,
            Window = handle,
            MessageType = XInternAtom(_display, "_NET_ACTIVE_WINDOW", 0),
            Format = 32,
            Source = FromUser,
        };
        XSendEvent(_display, XDefaultRootWindow(_display), 0, SubstructureRedirect | SubstructureNotify, in message);
        XFlush(_display);
    }

    /// <summary>Where the mouse is now, in pixels of the whole desktop.</summary>
    public PixelPoint Mouse()
    {
        if (_display == 0)
        {
            return default;
        }
        XQueryPointer(_display, XDefaultRootWindow(_display), out _, out _, out int x, out int y, out _, out _, out _);
        return new(x, y);
    }

    /// <summary>
    /// Lets go of the keyboard. Given to the root window, GNOME passes it on to the window the user was in
    /// before, so closing the island with Esc lets them type on there. (Given to no window, it stays with none.)
    /// </summary>
    public void ReleaseKeyboard()
    {
        if (_display != 0)
        {
            XSetInputFocus(_display, XDefaultRootWindow(_display), RevertToPointerRoot, 0);
            XFlush(_display);
        }
    }

    /// <summary>
    /// The island's window is as big as the open island; without this, its see-through part would swallow clicks
    /// meant for the window below. Only this part of the window takes the mouse; clicks elsewhere go through.
    /// </summary>
    public void SetInput(Rect part)
    {
        if (Handle(_island) is not (not 0 and var window))
        {
            return;
        }
        double k = _island!.RenderScaling;
        var area = new XRectangle { X = (short)(part.X * k), Y = (short)(part.Y * k), Width = (ushort)Math.Ceiling(part.Width * k), Height = (ushort)Math.Ceiling(part.Height * k) };
        XShapeCombineRectangles(_display, window, ShapeInput, 0, 0, in area, 1, ShapeSet, Unsorted);
        Nudge();
        XFlush(_display);
    }

    /// <summary>
    /// GNOME looks anew at what is under the mouse when the mouse leaves the area it found last or when a window
    /// moves, not when such an area changes. Without this, clicks beside the island are lost after the mouse was on
    /// it, until it is far away. So a window moves: a small one, out of sight.
    /// </summary>
    void Nudge()
    {
        if (_nudge == 0)
        {
            var unmanaged = new XSetWindowAttributes { OverrideRedirect = 1 };
            _nudge = XCreateWindow(_display, XDefaultRootWindow(_display), -20, -20, 10, 10, 0, 0, InputOutput, 0, OverrideRedirect, in unmanaged);
            XMapWindow(_display, _nudge);
        }
        _nudged = !_nudged;
        XMoveWindow(_display, _nudge, _nudged ? -40 : -20, -20); // Far enough to be a move on a scaled screen as well.
    }

    public void Dispose()
    {
        if (_display != 0)
        {
            XCloseDisplay(_display);
            _display = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct XRectangle
    {
        public short X, Y;
        public ushort Width, Height;
    }

    /// <summary>Only what is used of it.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 112)]
    struct XSetWindowAttributes
    {
        [FieldOffset(88)]
        public int OverrideRedirect;
    }

    /// <summary>XClientMessageEvent, filled up to the size of an XEvent (Xlib copies a whole one).</summary>
    [StructLayout(LayoutKind.Sequential, Size = 192)]
    struct XClientMessage
    {
        public int Type;
        public nint Serial;
        public int SendEvent;
        public nint Display, Window, MessageType;
        public int Format;
        public nint Source, Time, CurrentWindow;
    }

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, int onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial int XSendEvent(nint display, nint window, int propagate, nint mask, in XClientMessage message);

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XQueryPointer(nint display, nint window, out nint root, out nint child, out int x, out int y, out int windowX, out int windowY, out uint buttons);

    [LibraryImport("libX11.so.6")]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial nint XCreateWindow(nint display, nint parent, int x, int y, uint width, uint height, uint border, int depth, uint kind, nint visual, nint set, in XSetWindowAttributes attributes);

    [LibraryImport("libX11.so.6")]
    private static partial int XMapWindow(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    private static partial int XMoveWindow(nint display, nint window, int x, int y);

    [LibraryImport("libX11.so.6")]
    private static partial int XSetInputFocus(nint display, nint window, int revertTo, nint time);

    [LibraryImport("libXext.so.6")]
    private static partial void XShapeCombineRectangles(nint display, nint window, int kind, int x, int y, in XRectangle rectangles, int count, int op, int ordering);
}
