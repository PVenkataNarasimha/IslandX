using System.Text;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>
/// Tells devices on the local network where IslandX listens (mDNS), through Avahi, which Ubuntu runs. The entry
/// goes when this connection to the system bus closes, so a crash leaves nothing behind.
/// </summary>
sealed class Announcer : IDisposable
{
    const string Service = "org.freedesktop.Avahi", Group = "org.freedesktop.Avahi.EntryGroup";
    const int AnyNetwork = -1, AnyProtocol = -1;

    readonly Bus _bus = new(DBusAddress.System);
    string? _group;

    /// <summary>Null when it worked, else why not.</summary>
    /// <param name="txt">"key=value" lines that go with it.</param>
    public async Task<string?> PublishAsync(string name, string type, int port, IEnumerable<string> txt)
    {
        try
        {
            _group ??= await _bus.CallAsync(Service, "/", "org.freedesktop.Avahi.Server", "EntryGroupNew", static r => r.ReadObjectPathAsString());
            await _bus.CallAsync(Service, _group, Group, "Reset");
            await _bus.CallAsync(Service, _group, Group, "AddService", "iiussssqaay", (ref MessageWriter w) =>
            {
                w.WriteInt32(AnyNetwork);
                w.WriteInt32(AnyProtocol);
                w.WriteUInt32(0);
                w.WriteString(name);
                w.WriteString(type);
                w.WriteString(""); // .local
                w.WriteString(""); // This PC.
                w.WriteUInt16((ushort)port);
                var lines = w.WriteArrayStart(DBusType.Array);
                foreach (string line in txt)
                {
                    w.WriteArray(Encoding.UTF8.GetBytes(line));
                }
                w.WriteArrayEnd(lines);
            });
            await _bus.CallAsync(Service, _group, Group, "Commit");
            return null;
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return e.Message;
        }
    }

    public void Dispose() => _bus.Dispose();
}
