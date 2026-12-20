using System.Runtime.InteropServices;

namespace IslandX.Linux.Services;

/// <summary>
/// Tells when something is copied in any app: X11 says it (XFixes), and GNOME passes on what Wayland apps copy.
/// The same for text being selected (the PRIMARY selection). Its thread sleeps until then. It can't be stopped
/// once started, only not listened to.
/// </summary>
static unsafe partial class ClipboardWatch
{
    /// <summary>Runs <paramref name="copied"/> on this thread's context after every copy.</summary>
    public static void Start(Action copied) => Start("CLIPBOARD", copied);

    /// <summary>Runs <paramref name="changed"/> on this thread's context when the X11 <paramref name="selection"/> gets a new owner.</summary>
    public static void Start(string selection, Action changed)
    {
        var ui = SynchronizationContext.Current!;
        new Thread(() => Listen(selection, () => ui.Post(_ => changed(), null))) { IsBackground = true, Name = selection }.Start();
    }

    static void Listen(string selection, Action copied)
    {
        nint display = XOpenDisplay(0);
        if (display == 0 || XFixesQueryExtension(display, out int firstEvent, out _) == 0)
        {
            Console.Error.WriteLine($"IslandX: changes of {selection} aren't noticed (no XFixes).");
            return;
        }
        const nint OwnerChanged = 1;
        XFixesSelectSelectionInput(display, XDefaultRootWindow(display), XInternAtom(display, selection, 0), OwnerChanged);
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
