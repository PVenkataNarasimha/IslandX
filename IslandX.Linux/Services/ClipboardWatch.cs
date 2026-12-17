using System.Runtime.InteropServices;

namespace IslandX.Linux.Services;

/// <summary>
/// Tells when something is copied in any app: X11 says it (XFixes), and GNOME passes on what Wayland apps copy.
/// Its thread sleeps until then. It can't be stopped once started, only not listened to.
/// </summary>
static unsafe partial class ClipboardWatch
{
    /// <summary>Runs <paramref name="copied"/> on this thread's context after every copy.</summary>
    public static void Start(Action copied)
    {
        var ui = SynchronizationContext.Current!;
        new Thread(() => Listen(() => ui.Post(_ => copied(), null))) { IsBackground = true, Name = "Clipboard" }.Start();
    }

    static void Listen(Action copied)
    {
        nint display = XOpenDisplay(0);
        if (display == 0 || XFixesQueryExtension(display, out int firstEvent, out _) == 0)
        {
            Console.Error.WriteLine("IslandX: copies aren't noticed (no XFixes).");
            return;
        }
        const nint OwnerChanged = 1;
        XFixesSelectSelectionInput(display, XDefaultRootWindow(display), XInternAtom(display, "CLIPBOARD", 0), OwnerChanged);
        nint* e = stackalloc nint[24]; // As big as any XEvent; its type comes first.
        while (true)
        {
            XNextEvent(display, e);
            if (*(int*)e == firstEvent)
            {
                copied();
            }
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport("libX11.so.6")]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, int onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial int XNextEvent(nint display, nint* e);

    [LibraryImport("libXfixes.so.3")]
    private static partial int XFixesQueryExtension(nint display, out int firstEvent, out int firstError);

    [LibraryImport("libXfixes.so.3")]
    private static partial void XFixesSelectSelectionInput(nint display, nint window, nint selection, nint mask);
}
