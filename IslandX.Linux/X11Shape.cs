using System.Runtime.InteropServices;

namespace IslandX.Linux;

/// <summary>
/// Which part of an X11 window takes the mouse. The island's window is as big as the open island;
/// without this, its see-through part would swallow clicks meant for the window below.
/// </summary>
sealed partial class X11Shape : IDisposable
{
    const int ShapeInput = 2, ShapeSet = 0, Unsorted = 0;

    nint _display = XOpenDisplay(0);

    /// <summary>Only this rectangle (in pixels, from the window's top left) takes the mouse; clicks elsewhere go through.</summary>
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

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);

    [LibraryImport("libXext.so.6")]
    private static partial void XShapeCombineRectangles(nint display, nint window, int kind, int x, int y, in XRectangle rectangles, int count, int op, int ordering);
}
