using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// Tells devices on the local network where IslandX listens (mDNS), through Windows' DNS client: that service
/// answers on every network this PC is on, so IslandX listens to nothing for it. The entry goes when this is
/// disposed, and when IslandX ends in any way.
/// </summary>
public sealed class Announcer : IDisposable
{
    const int Pending = 9506; // DNS_REQUEST_PENDING: Windows answers later, on a thread of its own.

    readonly TaskCompletionSource<string?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Lock _gate = new();

    /// <summary>What Windows calls: kept here, and this object kept by <see cref="_self"/>, while an answer is due.</summary>
    readonly Answered _answered;
    GCHandle _self;

    /// <summary>The entry and the request with it, in memory that stays where it is: Windows wants both to take the entry back.</summary>
    IntPtr _entry, _request;
    bool _published, _removing, _disposed;

    public Announcer() => _answered = OnAnswered;

    /// <summary>Null when it worked, else why not.</summary>
    /// <param name="type">"_islandx._tcp"</param>
    /// <param name="txt">"key=value" lines that go with it.</param>
    public Task<string?> PublishAsync(string name, string type, int port, IEnumerable<string> txt)
    {
        lock (_gate)
        {
            string[][] lines = [.. txt.Select(line => line.Split('=', 2))];
            _entry = DnsServiceConstructInstance($"{name}.{type}.local", $"{Dns.GetHostName()}.local", IntPtr.Zero, IntPtr.Zero, (ushort)port, 0, 0,
                (uint)lines.Length, [.. lines.Select(l => l[0])], [.. lines.Select(l => l[1])]);
            if (_entry == IntPtr.Zero)
            {
                return Task.FromResult<string?>(Why(Marshal.GetLastPInvokeError()));
            }
            _self = GCHandle.Alloc(this);
            _request = Marshal.AllocHGlobal(Marshal.SizeOf<Request>());
            FillRequest();
            int error = DnsServiceRegister(_request, IntPtr.Zero);
            if (error != Pending)
            {
                Free();
                return Task.FromResult<string?>(Why(error));
            }
            return _answer.Task;
        }
    }

    void FillRequest() =>
        Marshal.StructureToPtr(new Request { Version = 1, Entry = _entry, Answered = Marshal.GetFunctionPointerForDelegate(_answered) }, _request, fDeleteOld: false);

    /// <summary>The entry is published, or not; or it is gone. <paramref name="entry"/> is a copy of it, ours to free.</summary>
    void OnAnswered(int error, IntPtr context, IntPtr entry)
    {
        lock (_gate)
        {
            if (entry != IntPtr.Zero)
            {
                DnsServiceFreeInstance(_entry);
                _entry = entry; // With the name it got: "...(1)" when another one on the network has that name.
                FillRequest();
            }
            if (_removing || error != 0)
            {
                Free();
            }
            else
            {
                _published = true;
                if (_disposed)
                {
                    Remove();
                }
            }
        }
        _answer.TrySetResult(error == 0 ? null : Why(error));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            if (_published && !_removing)
            {
                Remove();
            }
            // Not published yet: it goes as soon as Windows has answered.
        }
    }

    void Remove()
    {
        _removing = true;
        if (DnsServiceDeRegister(_request, IntPtr.Zero) != Pending)
        {
            Free();
        }
    }

    void Free()
    {
        _published = false;
        DnsServiceFreeInstance(_entry);
        Marshal.FreeHGlobal(_request);
        _self.Free();
    }

    static string Why(int error) => $"{new Win32Exception(error).Message} ({error})";

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void Answered(int error, IntPtr context, IntPtr entry);

    /// <summary>DNS_SERVICE_REGISTER_REQUEST. Network 0 is every one.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Request
    {
        public uint Version, Network;
        public IntPtr Entry, Answered, Context, Credentials;
        public int OverUnicast;
    }

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr DnsServiceConstructInstance(string name, string host, IntPtr ip4, IntPtr ip6, ushort port, ushort priority, ushort weight,
        uint count, string[] keys, string[] values);

    [DllImport("dnsapi.dll")]
    static extern void DnsServiceFreeInstance(IntPtr entry);

    [DllImport("dnsapi.dll")]
    static extern int DnsServiceRegister(IntPtr request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    static extern int DnsServiceDeRegister(IntPtr request, IntPtr cancel);
}
