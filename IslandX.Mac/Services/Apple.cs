using System.Runtime.InteropServices;
using System.Text;

namespace IslandX.Linux.Services;

/// <summary>macOS's own objects (Objective-C), for what .NET and Avalonia have no API for. Every name is Apple's.</summary>
static unsafe partial class ObjC
{
    const string Library = "/usr/lib/libobjc.A.dylib";

    static readonly Lock Gate = new();
    static readonly Dictionary<string, nint> Selectors = [];

    static ObjC()
    {
        // The classes below live here; Avalonia has loaded AppKit already.
        NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
    }

    [LibraryImport(Library, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport(Library, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint RegisterSelector(string name);

    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint PushPool();

    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void PopPool(nint pool);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint to, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint to, nint selector, nint a);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint to, nint selector, nint a, nint b);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint to, nint selector, nint a, nint b, nint c);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint to, nint selector, nint a, nint b, nint c, nint d);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial double SendForDouble(nint to, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint SendDouble(nint to, nint selector, double a);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial CGPoint SendForPoint(nint to, nint selector);

    public readonly record struct CGPoint(double X, double Y);

    public static nint Class(string name) => GetClass(name);

    static nint Selector(string name)
    {
        lock (Gate)
        {
            return Selectors.TryGetValue(name, out nint known) ? known : Selectors[name] = RegisterSelector(name);
        }
    }

    // A message to nothing answers 0, as in Objective-C itself.
    public static nint Call(nint to, string message) => Send(to, Selector(message));
    public static nint Call(nint to, string message, nint a) => Send(to, Selector(message), a);
    public static nint Call(nint to, string message, nint a, nint b) => Send(to, Selector(message), a, b);
    public static nint Call(nint to, string message, nint a, nint b, nint c) => Send(to, Selector(message), a, b, c);
    public static nint Call(nint to, string message, nint a, nint b, nint c, nint d) => Send(to, Selector(message), a, b, c, d);
    public static double Double(nint from, string message) => from == 0 ? 0 : SendForDouble(from, Selector(message));
    public static CGPoint Point(nint from, string message) => from == 0 ? default : SendForPoint(from, Selector(message));
    public static nint CallDouble(nint to, string message, double a) => SendDouble(to, Selector(message), a);

    /// <summary>A yes or no answer: only its lowest byte is set.</summary>
    public static bool Is(nint from, string question) => (byte)Call(from, question) != 0;
    public static bool Is(nint from, string question, nint a) => (byte)Call(from, question, a) != 0;
    public static bool Knows(nint what, string message) => Is(what, "respondsToSelector:", Selector(message));

    /// <summary>"" for nothing.</summary>
    public static string Text(nint text) => Marshal.PtrToStringUTF8(Call(text, "UTF8String")) ?? "";

    /// <summary>An Apple string; it goes with the current <see cref="Pool"/>.</summary>
    public static nint String(string text)
    {
        fixed (byte* bytes = Encoding.UTF8.GetBytes(text + "\0"))
        {
            return Call(Class("NSString"), "stringWithUTF8String:", (nint)bytes);
        }
    }

    public static IEnumerable<nint> Items(nint array)
    {
        nint count = Call(array, "count");
        for (nint i = 0; i < count; i++)
        {
            yield return Call(array, "objectAtIndex:", i);
        }
    }

    /// <summary>Frees what the calls inside made, at its end. Needed off the main thread, and in timers.</summary>
    public readonly ref struct Pool()
    {
        readonly nint _pool = PushPool();
        public void Dispose() => PopPool(_pool);
    }

    /// <summary>
    /// A block (Apple's closure) that runs <paramref name="run"/> with its first argument, on whatever thread
    /// Apple calls it, and answers with that argument, which matters only where Apple expects an answer: a
    /// monitor of the app's own events passes each one on that way. It is never freed: only for the few that stay until IslandX closes, or run once.
    /// </summary>
    public static nint Block(Action<nint> run)
    {
        var descriptor = (nint*)NativeMemory.Alloc((nuint)(2 * sizeof(nint)));
        (descriptor[0], descriptor[1]) = (0, sizeof(BlockLiteral));
        var block = (BlockLiteral*)NativeMemory.Alloc((nuint)sizeof(BlockLiteral));
        *block = new BlockLiteral
        {
            Class = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"),
            Flags = 1L << 28, // Global: Apple doesn't copy or free it.
            Invoke = &OnBlock,
            Descriptor = descriptor,
            Target = GCHandle.ToIntPtr(GCHandle.Alloc(run)),
        };
        return (nint)block;
    }

    struct BlockLiteral
    {
        public nint Class;
        public long Flags; // And 32 unused bits.
        public delegate* unmanaged<BlockLiteral*, nint, nint> Invoke;
        public nint* Descriptor;
        public nint Target;
    }

    [UnmanagedCallersOnly]
    static nint OnBlock(BlockLiteral* block, nint argument)
    {
        try
        {
            ((Action<nint>)GCHandle.FromIntPtr(block->Target).Target!)(argument);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: {e.Message}"); // It must not reach Apple's code.
        }
        return argument;
    }
}

/// <summary>The Mac's apps and sleep, as macOS tells every app about them (NSWorkspace).</summary>
static class Workspace
{
    public static nint Shared => ObjC.Call(ObjC.Class("NSWorkspace"), "sharedWorkspace");

    /// <summary>Runs <paramref name="heard"/> on the main thread at each such notification, until IslandX closes.</summary>
    public static void Listen(string notification, Action heard)
    {
        using var pool = new ObjC.Pool();
        ObjC.Call(ObjC.Call(Shared, "notificationCenter"), "addObserverForName:object:queue:usingBlock:",
            ObjC.String(notification), 0, ObjC.Call(ObjC.Class("NSOperationQueue"), "mainQueue"), ObjC.Block(_ => heard()));
    }
}

/// <summary>Core Foundation: the plain values and dictionaries that Apple's C functions answer with.</summary>
static unsafe partial class CF
{
    const string Library = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [LibraryImport(Library, EntryPoint = "CFRelease")]
    private static partial void ReleaseCore(nint value);

    [LibraryImport(Library)]
    private static partial nint CFNotificationCenterGetDistributedCenter();

    [LibraryImport(Library)]
    private static partial void CFNotificationCenterAddObserver(nint center, nint observer, delegate* unmanaged<nint, nint, nint, nint, nint, void> callback, nint name, nint from, nint behavior);

    public static void Release(nint value)
    {
        if (value != 0)
        {
            ReleaseCore(value);
        }
    }

    // Core Foundation's dictionaries, strings and numbers are Objective-C objects too.

    public static nint Item(nint dictionary, string key)
    {
        using var pool = new ObjC.Pool();
        return ObjC.Call(dictionary, "objectForKey:", ObjC.String(key));
    }

    public static long? Number(nint dictionary, string key) => Item(dictionary, key) is not 0 and var n ? ObjC.Call(n, "longLongValue") : null;

    public static bool Flag(nint dictionary, string key) => ObjC.Is(Item(dictionary, key), "boolValue");

    public static string Text(nint dictionary, string key) => ObjC.Text(Item(dictionary, key));

    static readonly List<Action> Observers = [];

    /// <summary>
    /// Runs <paramref name="heard"/> when any app announces <paramref name="name"/> to the whole Mac: a player's
    /// next song, the screen being locked. On the main thread, where this must be called.
    /// </summary>
    public static void Listen(string name, Action heard)
    {
        const nint DeliverImmediately = 4;
        using var pool = new ObjC.Pool();
        Observers.Add(heard);
        CFNotificationCenterAddObserver(CFNotificationCenterGetDistributedCenter(), Observers.Count, &OnHeard, ObjC.String(name), 0, DeliverImmediately);
    }

    [UnmanagedCallersOnly]
    static void OnHeard(nint center, nint observer, nint name, nint from, nint info)
    {
        try
        {
            Observers[(int)observer - 1]();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: {e.Message}");
        }
    }
}
