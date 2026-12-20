using System.Runtime.InteropServices;
using System.Text;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// Tells when an app starts or stops using a camera. The kernel says when a camera's device (/dev/video0 and
/// so on) is opened or closed; only then are the programs that hold it open looked up, a moment later, so a
/// quick look by an app listing cameras is let pass. Its thread sleeps until then. Started once; it stops
/// with IslandX.
/// </summary>
sealed unsafe partial class CameraWatch
{
    const uint Open = 0x20, CloseWrite = 0x08, CloseNoWrite = 0x10, Attrib = 0x04, Create = 0x100;
    static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);

    /// <summary>Where the devices are: /dev, or another folder for tests.</summary>
    readonly string _folder = Environment.GetEnvironmentVariable("ISLANDX_DEV_DIR") is { Length: > 0 } dir ? dir : "/dev";
    readonly Dictionary<int, string> _watched = [];
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly Lock _gate = new();
    int _inotify = -1;
    Timer? _settle;
    bool _started;

    /// <summary>Who uses a camera now (see <see cref="CameraUsers.Name"/>), on the UI thread, when that changed.</summary>
    public event Action<string?>? Changed;

    /// <summary>Who used it at the last look; null: nobody.</summary>
    public string? Users { get; private set; }

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _inotify = InotifyInit(0);
        if (_inotify < 0 || InotifyAddWatch(_inotify, _folder, Create | Attrib) < 0)
        {
            Console.Error.WriteLine($"IslandX: cameras aren't watched (error {Marshal.GetLastPInvokeError()}).");
            return;
        }
        foreach (string path in Directory.EnumerateFileSystemEntries(_folder, "video*"))
        {
            WatchDevice(path);
        }
        _settle = new Timer(_ => Look(), null, Timeout.Infinite, Timeout.Infinite);
        Users = CameraUsers.Name(Holders()); // Already in use: the starting point, not a change.
        new Thread(Listen) { IsBackground = true, Name = "Cameras" }.Start();
    }

    void WatchDevice(string path)
    {
        int watch = InotifyAddWatch(_inotify, path, Open | CloseWrite | CloseNoWrite);
        if (watch >= 0)
        {
            lock (_gate)
            {
                _watched[watch] = path;
            }
        }
        // Else not readable yet: a new camera gets the user's rights a moment after it appears (Attrib).
    }

    void Listen()
    {
        var buffer = new byte[4096];
        while (true)
        {
            nint read;
            fixed (byte* b = buffer)
            {
                read = Read(_inotify, b, buffer.Length);
            }
            if (read <= 0)
            {
                if (Marshal.GetLastPInvokeError() == 4) // Interrupted: read again.
                {
                    continue;
                }
                return;
            }
            bool camera = false;
            for (int at = 0; at + 16 <= read;)
            {
                int watch = BitConverter.ToInt32(buffer, at);
                uint mask = BitConverter.ToUInt32(buffer, at + 4);
                int length = BitConverter.ToInt32(buffer, at + 12);
                string name = length > 0 ? Encoding.UTF8.GetString(buffer, at + 16, length).TrimEnd('\0') : "";
                at += 16 + length;
                bool device;
                lock (_gate)
                {
                    device = _watched.ContainsKey(watch);
                }
                if (device)
                {
                    camera |= (mask & (Open | CloseWrite | CloseNoWrite)) != 0;
                }
                else if (name.StartsWith("video", StringComparison.Ordinal) && (mask & (Create | Attrib)) != 0)
                {
                    string path = Path.Combine(_folder, name);
                    bool known;
                    lock (_gate)
                    {
                        known = _watched.ContainsValue(path);
                    }
                    if (!known)
                    {
                        WatchDevice(path); // A camera was plugged in.
                    }
                }
            }
            if (camera)
            {
                _settle!.Change(Settle, Timeout.InfiniteTimeSpan);
            }
        }
    }

    /// <summary>On a pool thread.</summary>
    void Look()
    {
        string? users = CameraUsers.Name(Holders());
        _ui.Post(_ =>
        {
            if (users != Users)
            {
                Users = users;
                Changed?.Invoke(users);
            }
        }, null);
    }

    /// <summary>The names of the programs that have a camera open. Only this user's programs can be looked at, which are the ones that matter.</summary>
    List<string> Holders()
    {
        HashSet<string> devices;
        lock (_gate)
        {
            devices = [.. _watched.Values];
        }
        var names = new List<string>();
        if (devices.Count == 0)
        {
            return names;
        }
        foreach (string process in Directory.EnumerateDirectories("/proc"))
        {
            if (!char.IsAsciiDigit(Path.GetFileName(process)[0]))
            {
                continue;
            }
            try
            {
                foreach (string fd in Directory.EnumerateFileSystemEntries(Path.Combine(process, "fd")))
                {
                    if (new FileInfo(fd).LinkTarget is { } target && devices.Contains(target))
                    {
                        names.Add(File.ReadAllText(Path.Combine(process, "comm")).Trim());
                        break;
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another user's program, or one that just ended.
            }
        }
        return names;
    }

    [LibraryImport("libc", EntryPoint = "inotify_init1", SetLastError = true)]
    private static partial int InotifyInit(int flags);

    [LibraryImport("libc", EntryPoint = "inotify_add_watch", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int InotifyAddWatch(int fd, string path, uint mask);

    [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
    private static partial nint Read(int fd, byte* buffer, nint count);
}
