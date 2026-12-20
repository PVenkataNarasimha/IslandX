using System.Runtime.InteropServices;
using System.Text;

namespace IslandX.Linux.Services;

/// <summary>
/// The text selected in another app, for the quick note: the X11 PRIMARY selection, which GNOME also fills
/// from Wayland apps. Nothing is copied and the clipboard isn't touched. Only a selection made in the last two
/// minutes counts: some apps keep an old one after the text is no longer selected.
/// </summary>
static unsafe partial class SelectedText
{
    public const int MaxLength = 10_000;
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);
    static DateTime _selectedAt = DateTime.MinValue;
    static bool _watching;

    /// <summary>From then on, notices when text is selected.</summary>
    public static void Watch()
    {
        if (!_watching)
        {
            _watching = true;
            ClipboardWatch.Start("PRIMARY", () => _selectedAt = DateTime.UtcNow);
        }
    }

    /// <summary>"" when nothing was selected lately, or the app didn't answer in time.</summary>
    public static Task<string> ReadAsync() =>
        DateTime.UtcNow - _selectedAt > Fresh ? Task.FromResult("") : Task.Run(Read);

    static string Read()
    {
        nint display = XOpenDisplay(0);
        if (display == 0)
        {
            return "";
        }
        nint window = 0;
        try
        {
            nint primary = XInternAtom(display, "PRIMARY", 0), utf8 = XInternAtom(display, "UTF8_STRING", 0);
            nint into = XInternAtom(display, "ISLANDX_SELECTION", 0), incr = XInternAtom(display, "INCR", 0);
            if (XGetSelectionOwner(display, primary) == 0)
            {
                return "";
            }
            window = XCreateSimpleWindow(display, XDefaultRootWindow(display), 0, 0, 1, 1, 0, 0, 0);
            XConvertSelection(display, primary, utf8, into, window, 0);
            XFlush(display);
            const int SelectionNotify = 31;
            nint* e = stackalloc nint[24]; // As big as any XEvent.
            var until = DateTime.UtcNow.AddMilliseconds(600);
            while (DateTime.UtcNow < until)
            {
                if (XPending(display) == 0)
                {
                    Thread.Sleep(10);
                    continue;
                }
                XNextEvent(display, e);
                if (*(int*)e != SelectionNotify)
                {
                    continue;
                }
                if (e[7] == 0) // No property: the app has no text to give.
                {
                    return "";
                }
                if (XGetWindowProperty(display, window, into, 0, MaxLength, 1, 0, out nint type, out _, out nint count, out _, out nint data) != 0)
                {
                    return "";
                }
                try
                {
                    // INCR: too big to come at once, more than a note wants.
                    string text = type == incr || data == 0 ? "" : Encoding.UTF8.GetString((byte*)data, (int)Math.Min(count, MaxLength * 4));
                    return text.Length > MaxLength ? text[..MaxLength] : text;
                }
                finally
                {
                    if (data != 0)
                    {
                        XFree(data);
                    }
                }
            }
            return "";
        }
        finally
        {
            if (window != 0)
            {
                XDestroyWindow(display, window);
            }
            XCloseDisplay(display);
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, int onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial nint XGetSelectionOwner(nint display, nint selection);

    [LibraryImport("libX11.so.6")]
    private static partial nint XCreateSimpleWindow(nint display, nint parent, int x, int y, uint width, uint height, uint border, nuint borderColor, nuint background);

    [LibraryImport("libX11.so.6")]
    private static partial int XDestroyWindow(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    private static partial int XConvertSelection(nint display, nint selection, nint target, nint property, nint requestor, nint time);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XPending(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XNextEvent(nint display, nint* e);

    [LibraryImport("libX11.so.6")]
    private static partial int XGetWindowProperty(nint display, nint window, nint property, nint offset, nint length, int delete, nint type,
        out nint actualType, out int actualFormat, out nint count, out nint bytesAfter, out nint data);

    [LibraryImport("libX11.so.6")]
    private static partial int XFree(nint data);
}
