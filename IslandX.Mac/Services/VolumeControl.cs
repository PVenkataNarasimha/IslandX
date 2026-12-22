using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// macOS's list of sound devices and apps that use them (Core Audio): objects with properties, each told
/// about when it changes.
/// </summary>
static unsafe partial class CoreAudio
{
    public const uint System = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct Property(string name, string scope = "glob", uint element = 0)
    {
        public uint Name = Code(name), Scope = Code(scope), Element = element;
    }

    /// <summary>Apple names these with four letters.</summary>
    public static uint Code(string four) => ((uint)four[0] << 24) | ((uint)four[1] << 16) | ((uint)four[2] << 8) | four[3];

    public static bool Has(uint item, Property p) => item != 0 && AudioObjectHasProperty(item, p) != 0;

    /// <summary>Null when the device doesn't have it.</summary>
    public static T? Get<T>(uint item, Property p) where T : unmanaged
    {
        T value = default;
        uint size = (uint)sizeof(T);
        return Has(item, p) && AudioObjectGetPropertyData(item, p, 0, 0, ref size, &value) == 0 ? value : null;
    }

    public static bool Set<T>(uint item, Property p, T value) where T : unmanaged => AudioObjectSetPropertyData(item, p, 0, 0, (uint)sizeof(T), &value) == 0;

    public static uint[] List(uint item, Property p)
    {
        if (!Has(item, p) || AudioObjectGetPropertyDataSize(item, p, 0, 0, out uint size) != 0 || size < sizeof(uint))
        {
            return [];
        }
        var list = new uint[size / sizeof(uint)];
        fixed (uint* to = list)
        {
            return AudioObjectGetPropertyData(item, p, 0, 0, ref size, to) == 0 ? list[..(int)(size / sizeof(uint))] : [];
        }
    }

    /// <summary>Runs <paramref name="changed"/> on macOS's sound thread at each change, until the result is disposed.</summary>
    public static IDisposable Watch(uint item, Property p, Action changed) => new Listener(item, p, changed);

    sealed class Listener : IDisposable
    {
        readonly uint _item;
        readonly Property _property;
        readonly GCHandle _changed;
        readonly bool _added;

        public Listener(uint item, Property p, Action changed)
        {
            (_item, _property, _changed) = (item, p, GCHandle.Alloc(changed));
            _added = Has(item, p) && AudioObjectAddPropertyListener(item, p, &OnChange, GCHandle.ToIntPtr(_changed)) == 0;
        }

        /// <summary>The handle stays: a last call may be on its way.</summary>
        public void Dispose()
        {
            if (_added)
            {
                AudioObjectRemovePropertyListener(_item, _property, &OnChange, GCHandle.ToIntPtr(_changed));
            }
        }
    }

    [UnmanagedCallersOnly]
    static int OnChange(uint item, uint count, Property* properties, nint changed)
    {
        ((Action)GCHandle.FromIntPtr(changed).Target!)();
        return 0;
    }

    const string Library = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";

    [LibraryImport(Library)]
    private static partial byte AudioObjectHasProperty(uint item, in Property p);

    [LibraryImport(Library)]
    private static partial int AudioObjectGetPropertyData(uint item, in Property p, uint qualifierSize, nint qualifier, ref uint size, void* data);

    [LibraryImport(Library)]
    private static partial int AudioObjectGetPropertyDataSize(uint item, in Property p, uint qualifierSize, nint qualifier, out uint size);

    [LibraryImport(Library)]
    private static partial int AudioObjectSetPropertyData(uint item, in Property p, uint qualifierSize, nint qualifier, uint size, void* data);

    [LibraryImport(Library)]
    private static partial int AudioObjectAddPropertyListener(uint item, in Property p, delegate* unmanaged<uint, uint, Property*, nint, int> listener, nint client);

    [LibraryImport(Library)]
    private static partial int AudioObjectRemovePropertyListener(uint item, in Property p, delegate* unmanaged<uint, uint, Property*, nint, int> listener, nint client);
}

/// <summary>
/// The volume of the speakers or the microphone in use, through Core Audio, which tells about changes: nothing
/// polls. Use it on the UI thread.
/// </summary>
/// <param name="kind">"sink" for the speakers, "source" for the microphone.</param>
sealed class VolumeControl(string kind) : IDisposable
{
    static readonly CoreAudio.Property Microphone = new("dIn "), InUse = new("gone"), Users = new("prs#");

    readonly bool _isMicrophone = kind == "source";
    readonly CoreAudio.Property _default = new(kind == "source" ? "dIn " : "dOut");
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly List<IDisposable> _watched = [], _always = [];
    uint _device;
    CoreAudio.Property _level;
    DateTime _setAt;

    /// <summary>For a microphone without a mute switch of its own: how loud it was.</summary>
    int _before = 70;

    string Scope => _isMicrophone ? "inpt" : "outp";
    CoreAudio.Property Mute => new("mute", Scope);

    /// <summary>0 to 100; null when there is no device, or it has no volume of its own (many screens).</summary>
    public int? Level { get; private set; }

    public bool Muted { get; private set; }

    /// <summary>The argument is true when something else changed the volume (the keyboard, the menu bar).</summary>
    public event Action<bool>? Changed;

    /// <summary>An app started or stopped recording, or the microphone changed. Once at the start too.</summary>
    public event Action? RecordersChanged;

    public void Start()
    {
        _always.Add(CoreAudio.Watch(CoreAudio.System, _default, () => Later(UseDevice)));
        UseDevice();
        if (!_isMicrophone)
        {
            _always.Add(CoreAudio.Watch(CoreAudio.System, Users, () => Later(TellRecorders)));
            _always.Add(CoreAudio.Watch(CoreAudio.System, Microphone, () => Later(WatchRecorders)));
            WatchRecorders();
        }
    }

    void Later(Action action) => _ui.Post(_ => action(), null);

    // Who records

    IDisposable? _inUse;

    void WatchRecorders()
    {
        _inUse?.Dispose();
        _inUse = CoreAudio.Watch(CoreAudio.Get<uint>(CoreAudio.System, Microphone) ?? 0, InUse, () => Later(TellRecorders));
        TellRecorders();
    }

    void TellRecorders() => RecordersChanged?.Invoke();

    /// <summary>The apps that record from a microphone now, by name.</summary>
    public static Task<IReadOnlySet<string>> RecordingAppsAsync()
    {
        var apps = new HashSet<string>();
        if (CoreAudio.Has(CoreAudio.System, Users)) // From macOS 14 on.
        {
            using var pool = new ObjC.Pool();
            foreach (uint user in CoreAudio.List(CoreAudio.System, Users).Where(u => CoreAudio.Get<uint>(u, new("piri")) is > 0))
            {
                if (CoreAudio.Get<nint>(user, new("pbid")) is { } bundle and not 0)
                {
                    if (MacStatus.OwnerApp(ObjC.Text(bundle)) is { } id && InstalledApps.RunningName(id) is { } name)
                    {
                        apps.Add(name);
                    }
                    CF.Release(bundle);
                }
            }
        }
        else if (CoreAudio.Get<uint>(CoreAudio.Get<uint>(CoreAudio.System, Microphone) ?? 0, InUse) is > 0)
        {
            apps.Add("Microphone");
        }
        return Task.FromResult<IReadOnlySet<string>>(apps);
    }

    // The volume

    /// <summary>Other speakers or another microphone: follow that one.</summary>
    void UseDevice()
    {
        FindDevice();
        _watched.ForEach(w => w.Dispose());
        _watched.Clear();
        if (_device != 0)
        {
            _watched.Add(CoreAudio.Watch(_device, _level, () => Later(Read)));
            _watched.Add(CoreAudio.Watch(_device, Mute, () => Later(Read)));
        }
        Read();
    }

    void FindDevice()
    {
        _device = CoreAudio.Get<uint>(CoreAudio.System, _default) ?? 0;
        // The volume the menu bar shows; else the device's own, for all channels or the first.
        _level = new CoreAudio.Property[] { new("vmvc", Scope), new("volm", Scope), new("volm", Scope, 1) }.FirstOrDefault(p => CoreAudio.Has(_device, p));
    }

    void Read()
    {
        int? level = CoreAudio.Get<float>(_device, _level) is { } l ? (int)Math.Round(l * 100) : null;
        bool muted = CoreAudio.Get<uint>(_device, Mute) is { } m ? m != 0 : _isMicrophone && level == 0;
        if (DateTime.UtcNow - _setAt >= TimeSpan.FromMilliseconds(700) && (level != Level || muted != Muted))
        {
            bool first = Level is null;
            (Level, Muted) = (level, muted);
            Changed?.Invoke(!first);
        }
    }

    public void Set(int percent)
    {
        Level = Math.Clamp(percent, 0, 100);
        _setAt = DateTime.UtcNow;
        CoreAudio.Set(_device, _level, Level.Value / 100f);
        if (Muted && Level > 0)
        {
            CoreAudio.Set(_device, Mute, 0u);
            Muted = false;
        }
        Changed?.Invoke(false);
    }

    public void ToggleMute()
    {
        Muted = !Muted;
        _setAt = DateTime.UtcNow;
        if (!CoreAudio.Set(_device, Mute, Muted ? 1u : 0u))
        {
            if (Muted)
            {
                _before = Level is > 0 and var loud ? loud : _before;
            }
            Level = Muted ? 0 : _before;
            CoreAudio.Set(_device, _level, Level.Value / 100f);
        }
        Changed?.Invoke(false);
    }

    /// <summary>Reads it now: for the microphone, which nothing listens to while the page with its slider is closed.</summary>
    public Task ReadAsync()
    {
        FindDevice();
        Read();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _inUse?.Dispose();
        _watched.Concat(_always).ToList().ForEach(w => w.Dispose());
    }
}
