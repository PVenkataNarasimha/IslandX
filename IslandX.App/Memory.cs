using System.Runtime;
using System.Windows.Threading;

namespace IslandX.App;

/// <summary>
/// Gives the memory of a window or of the dashboard back to Windows a while after it closed. .NET would keep it until
/// it needs room, which may be never in an app that rests most of the time. On the UI thread.
/// </summary>
static class Memory
{
    static readonly DispatcherTimer Wait = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };

    static Memory() => Wait.Tick += (_, _) =>
    {
        Wait.Stop();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    };

    /// <summary>In 15 seconds, once for everything that closes until then.</summary>
    public static void GiveBackSoon()
    {
        Wait.Stop();
        Wait.Start();
    }

    /// <summary>The dashboard is open again: not now.</summary>
    public static void Keep() => Wait.Stop();
}
