using System.Runtime.InteropServices;

namespace IslandX.Linux;

/// <summary>The few X11 calls Avalonia has no API for: which part of the window takes the mouse, and taking and letting go of the keyboard.</summary>
sealed partial class X11Window : IDisposable
{
    const int ShapeInput = 2, ShapeSet = 0, Unsorted = 0, RevertToPointerRoot = 1, ClientMessage = 33;
    const nint SubstructureNotify = 1 << 19, SubstructureRedirect = 1 << 20, FromUser = 2;

    nint _display = XOpenDisplay(0);

    /// <summary>
    /// Asks the desktop for the keyboard, as a wish of the user and without a time. Window.Activate sends the
    /// click's time, which GNOME often finds older than the click it saw itself, and then refuses.
    /// </summary>
    public void TakeKeyboard(nint window)
    {
        if (_display == 0)
        {
            return;
        }
        var message = new XClientMessage
        {
            Type = ClientMessage,
            Window = window,
            MessageType = XInternAtom(_display, "_NET_ACTIVE_WINDOW", 0),
            Format = 32,
            Source = FromUser,
        };
        XSendEvent(_display, XDefaultRootWindow(_display), 0, SubstructureRedirect | SubstructureNotify, in message);
        XFlush(_display);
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
    /// meant for the window below. Only this rectangle (in pixels, from the window's top left) takes the mouse; clicks elsewhere go through.</summary>
    public void SetInput(nint window, int x, int y, int width, int height)
    {
        if (_display == 0)
        {
            return;
        }
        var area = new XRectangle { X = (short)x, Y = (short)y, Width = (ushort)width, Height = (ushort)height };
        XShapeCombineRectangles(_display, window, ShapeInput, 0, 0, in area, 1, ShapeSet, Unsorted);
        XFlush(_display);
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
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XSetInputFocus(nint display, nint window, int revertTo, nint time);

    [LibraryImport("libXext.so.6")]
    private static partial void XShapeCombineRectangles(nint display, nint window, int kind, int x, int y, in XRectangle rectangles, int count, int op, int ordering);
}
