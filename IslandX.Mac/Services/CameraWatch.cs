using System.Runtime.InteropServices;

namespace IslandX.Linux.Services;

/// <summary>
/// Tells when an app starts or stops using a camera, as macOS says it (Core Media I/O). It needs no permission,
/// never opens the camera, and macOS doesn't say which app. Started once; it stops with IslandX.
/// </summary>
sealed unsafe partial class CameraWatch
{
    static readonly CoreAudio.Property Devices = new("dev#"), InUse = new("gone", "****", uint.MaxValue);

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly HashSet<uint> _watched = [];
    readonly Timer _settle;
    GCHandle _self;

    /// <summary>"" when a camera came into use, null when none is any more; on the UI thread.</summary>
    public event Action<string?>? Changed;

    /// <summary>"" while a camera is in use.</summary>
    public string? Users { get; private set; }

    public CameraWatch() => _settle = new Timer(_ => _ui.Post(_ => Look(), null), null, Timeout.Infinite, Timeout.Infinite);

    public void Start()
    {
        if (_self.IsAllocated)
        {
            return;
        }
        _self = GCHandle.Alloc(this);
        CMIOObjectAddPropertyListener(CoreAudio.System, Devices, &OnChange, GCHandle.ToIntPtr(_self));
        Users = Read(); // Already in use: the starting point, not a change.
    }

    string? Read()
    {
        bool used = false;
        if (CMIOObjectGetPropertyDataSize(CoreAudio.System, Devices, 0, 0, out uint size) != 0 || size == 0)
        {
            return null;
        }
        var cameras = new uint[size / sizeof(uint)];
        fixed (uint* to = cameras)
        {
            if (CMIOObjectGetPropertyData(CoreAudio.System, Devices, 0, 0, size, out size, to) != 0)
            {
                return null;
            }
        }
        foreach (uint camera in cameras.Take((int)(size / sizeof(uint))))
        {
            if (_watched.Add(camera))
            {
                CMIOObjectAddPropertyListener(camera, InUse, &OnChange, GCHandle.ToIntPtr(_self));
            }
            uint on = 0;
            used |= CMIOObjectGetPropertyData(camera, InUse, 0, 0, sizeof(uint), out _, &on) == 0 && on != 0;
        }
        return used ? "" : null;
    }

    void Look()
    {
        string? now = Read();
        if (now != Users)
        {
            Users = now;
            Changed?.Invoke(now);
        }
    }

    [UnmanagedCallersOnly]
    static int OnChange(uint item, uint count, CoreAudio.Property* properties, nint self)
    {
        ((CameraWatch)GCHandle.FromIntPtr(self).Target!)._settle.Change(500, Timeout.Infinite); // A camera starts in several steps.
        return 0;
    }

    const string Library = "/System/Library/Frameworks/CoreMediaIO.framework/CoreMediaIO";

    [LibraryImport(Library)]
    private static partial int CMIOObjectGetPropertyDataSize(uint item, in CoreAudio.Property p, uint qualifierSize, nint qualifier, out uint size);

    [LibraryImport(Library)]
    private static partial int CMIOObjectGetPropertyData(uint item, in CoreAudio.Property p, uint qualifierSize, nint qualifier, uint size, out uint used, void* data);

    [LibraryImport(Library)]
    private static partial int CMIOObjectAddPropertyListener(uint item, in CoreAudio.Property p, delegate* unmanaged<uint, uint, CoreAudio.Property*, nint, int> listener, nint client);
}
