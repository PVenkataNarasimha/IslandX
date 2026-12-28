using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace IslandX.Linux.Services;

/// <summary>
/// Tells devices on the local network where IslandX listens (mDNS), through macOS's Bonjour. macOS asks the user
/// once whether IslandX may. The entry goes when this is disposed, and when IslandX ends in any way.
/// </summary>
sealed unsafe partial class Announcer : IDisposable
{
    readonly TaskCompletionSource<string?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    GCHandle _self;
    nint _entry;

    /// <summary>Null when it worked, else why not. While macOS waits for the user's answer, so does this.</summary>
    /// <param name="txt">"key=value" lines that go with it.</param>
    public Task<string?> PublishAsync(string name, string type, int port, IEnumerable<string> txt)
    {
        const uint AnyNetwork = 0;
        _self = GCHandle.Alloc(this);
        // Each line has its length in front.
        byte[] lines = [.. txt.Select(Encoding.UTF8.GetBytes).SelectMany(line => line.Prepend((byte)line.Length))];
        ushort bigEndian = BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness((ushort)port) : (ushort)port;
        int error = DNSServiceRegister(out _entry, 0, AnyNetwork, name, type, null, null, bigEndian, (ushort)lines.Length, lines, &OnAnswer, GCHandle.ToIntPtr(_self));
        if (error == 0)
        {
            error = DNSServiceSetDispatchQueue(_entry, NativeLibrary.GetExport(NativeLibrary.Load(Library), "_dispatch_main_q"));
        }
        if (error != 0)
        {
            _answer.TrySetResult(Why(error));
        }
        return _answer.Task;
    }

    static string Why(int error) => error == -65570 ? "macOS doesn't let IslandX: System Settings > Privacy & Security > Local Network" : $"Bonjour's error {error}";

    [UnmanagedCallersOnly]
    static void OnAnswer(nint entry, uint flags, int error, byte* name, byte* type, byte* domain, nint self) =>
        ((Announcer)GCHandle.FromIntPtr(self).Target!)._answer.TrySetResult(error == 0 ? null : Why(error));

    /// <summary>On the main thread, as the answer: none comes after this.</summary>
    public void Dispose()
    {
        if (_entry != 0)
        {
            DNSServiceRefDeallocate(_entry);
            _entry = 0;
        }
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    const string Library = "/usr/lib/libSystem.B.dylib";

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int DNSServiceRegister(out nint entry, uint flags, uint network, string name, string type, string? domain, string? host, ushort port,
        ushort txtLength, byte[] txt, delegate* unmanaged<nint, uint, int, byte*, byte*, byte*, nint, void> answer, nint context);

    [LibraryImport(Library)]
    private static partial int DNSServiceSetDispatchQueue(nint entry, nint queue);

    [LibraryImport(Library)]
    private static partial void DNSServiceRefDeallocate(nint entry);
}
