using IslandX.Core;
using Tmds.DBus.Protocol;
using Parts = System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, Tmds.DBus.Protocol.VariantValue>>;

namespace IslandX.Linux.Services;

/// <summary>A paired Bluetooth device; its battery in percent when it tells.</summary>
sealed record BluetoothDevice(string Path, string Name, bool Connected, int? Battery);

/// <summary>Bluetooth is on or off, and the paired devices, connected ones first.</summary>
sealed record BluetoothState(bool On, IReadOnlyList<BluetoothDevice> Devices);

/// <summary>Bluetooth through BlueZ, Linux's own: the switch, the paired devices, and a signal when one connects or leaves.</summary>
/// <param name="system">The system bus.</param>
sealed class Bluetooth(Bus system, RadioBlocks blocks)
{
    const string Service = "org.bluez", Adapter = "org.bluez.Adapter1", Device = "org.bluez.Device1", Battery = "org.bluez.Battery1";
    const string ObjectManager = "org.freedesktop.DBus.ObjectManager";

    readonly ConnectionTracker _tracker = new();
    HashSet<string> _known = [];
    bool _started, _reading, _again;

    /// <summary>Null without Bluetooth, and until it has been read.</summary>
    public BluetoothState? Current { get; private set; }

    /// <summary>The switch or a device changed.</summary>
    public event Action? Changed;

    /// <summary>A device connected (true) or disconnected. Not for those connected already when IslandX started.</summary>
    public event Action<string, bool>? DeviceChanged;

    public async Task WatchAsync()
    {
        foreach (string part in new[] { Adapter, Device, Battery })
        {
            await system.WatchAsync(Bus.Changes(of: part), Refresh);
        }
        foreach (string member in new[] { "InterfacesAdded", "InterfacesRemoved" })
        {
            await system.WatchAsync(new MatchRule { Type = MessageType.Signal, Interface = ObjectManager, Member = member, Path = "/" }, Refresh);
        }
        Refresh();
    }

    async void Refresh()
    {
        _again = true;
        if (_reading)
        {
            return;
        }
        _reading = true;
        while (_again)
        {
            await Task.Delay(200); // Signals come in bursts.
            _again = false;
            await ReadAsync();
        }
        _reading = false;
    }

    async Task ReadAsync()
    {
        Dictionary<string, Parts> objects;
        try
        {
            objects = await ObjectsAsync();
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            objects = []; // No Bluetooth service.
        }
        var adapters = objects.Values.Where(p => p.ContainsKey(Adapter)).Select(p => p[Adapter]).ToList();
        var devices = objects.Where(o => o.Value.TryGetValue(Device, out var d) && d.TryGetValue("Paired", out var paired) && paired.GetBool())
            .Select(o => ToDevice(o.Key, o.Value)).OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
        // Some PCs take the adapter away while it is blocked: it is still there to be switched on.
        Current = adapters.Count > 0 || await blocks.HasBluetoothAsync()
            ? new(adapters.Any(a => a.TryGetValue("Powered", out var on) && on.GetBool()), devices) : null;

        var changes = devices.Select(d => (d.Name, Now: _tracker.Set(d.Path, d.Name, d.Connected))).ToList();
        var paths = devices.Select(d => d.Path).ToHashSet();
        changes.AddRange(_known.Except(paths).Select(gone => (_tracker.NameOf(gone) ?? "", _tracker.Remove(gone))));
        _known = paths;
        if (_started)
        {
            foreach (var (name, now) in changes)
            {
                if (now is { } connected)
                {
                    DeviceChanged?.Invoke(name, connected);
                }
            }
        }
        _started = true;
        Changed?.Invoke();
    }

    static BluetoothDevice ToDevice(string path, Parts parts)
    {
        var d = parts[Device];
        int? battery = parts.TryGetValue(Battery, out var b) && b.TryGetValue("Percentage", out var p) ? p.GetByte() : null;
        return new(path, d.TryGetValue("Alias", out var name) ? name.GetString() : "Device", d.TryGetValue("Connected", out var c) && c.GetBool(), battery);
    }

    Task<Dictionary<string, Parts>> ObjectsAsync() => system.CallAsync(Service, "/", ObjectManager, "GetManagedObjects", static r =>
    {
        var objects = new Dictionary<string, Parts>();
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
    });

    /// <summary>Null when it worked, else why not.</summary>
    public async Task<string?> SetOnAsync(bool on)
    {
        if (on)
        {
            await blocks.UnblockBluetoothAsync();
        }
        for (int i = 0; ; i++)
        {
            string? error;
            try
            {
                string? adapter = (await ObjectsAsync()).FirstOrDefault(o => o.Value.ContainsKey(Adapter)).Key;
                error = adapter is null ? "no Bluetooth adapter" : await system.SetAsync(Service, adapter, Adapter, "Powered", on);
            }
            catch (Exception e) when (Bus.IsRefusal(e))
            {
                error = e.Message;
            }
            if (error is null || i == 7)
            {
                return error;
            }
            await Task.Delay(400); // Just unblocked, it takes a moment to come back.
        }
    }

    /// <summary>Null when it worked, else why not (mostly: the device is off or far away).</summary>
    public async Task<string?> SetConnectedAsync(BluetoothDevice device, bool connected)
    {
        try
        {
            await system.CallAsync(Service, device.Path, Device, connected ? "Connect" : "Disconnect", patience: TimeSpan.FromSeconds(30));
            return null;
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return e.Message;
        }
    }
}

/// <summary>GNOME's airplane mode, and its block on Bluetooth alone.</summary>
/// <param name="session">The session bus.</param>
sealed class RadioBlocks(Bus session)
{
    const string Service = "org.gnome.SettingsDaemon.Rfkill", ObjectPath = "/org/gnome/SettingsDaemon/Rfkill";

    public event Action? Changed;

    public Task WatchAsync() => session.WatchAsync(Bus.Changes(ObjectPath), () => Changed?.Invoke());

    /// <summary>Null when this PC has no radios, or the desktop no airplane mode.</summary>
    public async Task<bool?> AirplaneModeAsync() => await ReadAsync("HasAirplaneMode") == true ? await ReadAsync("AirplaneMode") : null;

    public Task<string?> SetAirplaneModeAsync(bool on) => session.SetAsync(Service, ObjectPath, Service, "AirplaneMode", on);

    public async Task<bool> HasBluetoothAsync() => await ReadAsync("BluetoothHasAirplaneMode") ?? false;

    public Task UnblockBluetoothAsync() => session.SetAsync(Service, ObjectPath, Service, "BluetoothAirplaneMode", false);

    async Task<bool?> ReadAsync(string property)
    {
        try
        {
            return (await session.GetAsync(Service, ObjectPath, Service, property)).GetBool();
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return null;
        }
    }
}
