using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>
/// A D-Bus connection made at the first question: the session bus (the desktop) or the system bus (network,
/// Bluetooth, power). Calls throw when the service isn't there or refuses. Use it on the UI thread; signals come there too.
/// </summary>
sealed class Bus(string? address) : IDisposable
{
    const string Properties = "org.freedesktop.DBus.Properties";
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    public delegate void Write(ref MessageWriter writer);
    public delegate T Read<T>(Reader reader);

    Task<DBusConnection>? _connection;

    /// <summary>A call that failed because the service isn't there, refused or didn't answer: nothing is wrong in IslandX.</summary>
    public static bool IsRefusal(Exception e) => e is DBusExceptionBase or TimeoutException or InvalidOperationException;

    async Task<DBusConnection> ConnectAsync()
    {
        if (_connection is { IsFaulted: true })
        {
            _connection = null; // It may be there by now.
        }
        return await (_connection ??= Open());

        async Task<DBusConnection> Open()
        {
            var bus = new DBusConnection(address ?? throw new InvalidOperationException("no D-Bus"));
            await bus.ConnectAsync();
            return bus;
        }
    }

    public async Task CallAsync(string service, string path, string from, string member, string? signature = null, Write? write = null, TimeSpan? patience = null)
    {
        var bus = await ConnectAsync();
        await bus.CallMethodAsync(Message(bus, service, path, from, member, signature, write)).WaitAsync(patience ?? Patience);
    }

    public async Task<T> CallAsync<T>(string service, string path, string from, string member, Read<T> read, string? signature = null, Write? write = null, TimeSpan? patience = null)
    {
        var bus = await ConnectAsync();
        return await bus.CallMethodAsync(Message(bus, service, path, from, member, signature, write),
            static (Message m, object? read) => ((Read<T>)read!)(m.GetBodyReader()), read).WaitAsync(patience ?? Patience);
    }

    /// <summary>Reads what GetManagedObjects answers: the properties of each interface of each object.</summary>
    public static Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>> ReadObjects(Reader r)
    {
        var objects = new Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>>();
        var end = r.ReadDictionaryStart();
        while (r.HasNext(end))
        {
            var parts = objects[r.ReadObjectPathAsString()] = [];
            var partsEnd = r.ReadDictionaryStart();
            while (r.HasNext(partsEnd))
            {
                string name = r.ReadString();
                parts[name] = r.ReadDictionaryOfStringToVariantValue();
            }
        }
        return objects;
    }

    static MessageBuffer Message(DBusConnection bus, string service, string path, string from, string member, string? signature, Write? write)
    {
        var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(service, path, from, member, signature);
        write?.Invoke(ref w);
        return w.CreateMessage();
    }

    public Task<VariantValue> GetAsync(string service, string path, string from, string property) =>
        CallAsync(service, path, Properties, "Get", static r => r.ReadVariantValue(), "ss", (ref MessageWriter w) =>
        {
            w.WriteString(from);
            w.WriteString(property);
        });

    /// <summary>Sets a property. Null when it worked, else why not.</summary>
    public async Task<string?> SetAsync(string service, string path, string from, string property, VariantValue value)
    {
        try
        {
            await CallAsync(service, path, Properties, "Set", "ssv", (ref MessageWriter w) =>
            {
                w.WriteString(from);
                w.WriteString(property);
                w.WriteVariant(value);
            });
            return null;
        }
        catch (Exception e) when (IsRefusal(e))
        {
            return e.Message;
        }
    }

    /// <summary>Runs <paramref name="then"/> at every such signal, until this is disposed.</summary>
    public Task WatchAsync(MatchRule signals, Action then) => WatchAsync(signals, static _ => true, _ => then());

    public async Task WatchAsync<T>(MatchRule signals, Read<T> read, Action<T> then)
    {
        var bus = await ConnectAsync();
        await bus.AddMatchAsync(signals, static (Message m, object? read) => ((Read<T>)read!)(m.GetBodyReader()), (Notification<T> n) =>
        {
            if (!n.IsCompletion)
            {
                then(n.Value);
            }
        }, SynchronizationContext.Current!, ObserverFlags.None, read);
    }

    /// <summary>The signals that say properties changed: of the object at <paramref name="path"/>, or of this interface (<paramref name="of"/>) anywhere.</summary>
    public static MatchRule Changes(string? path = null, string? of = null) =>
        new() { Type = MessageType.Signal, Interface = Properties, Member = "PropertiesChanged", Path = path, Arg0 = of };

    public void Dispose()
    {
        if (_connection is { IsCompletedSuccessfully: true } bus)
        {
            bus.Result.Dispose();
        }
    }
}
