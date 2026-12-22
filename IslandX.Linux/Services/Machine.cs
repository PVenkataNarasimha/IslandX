using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>The PC's switches and what its desktop tells, over one connection to each D-Bus. Use it on the UI thread.</summary>
sealed class Machine : IDisposable
{
    readonly Bus _system = new(DBusAddress.System);

    public Bus Session { get; } = new(DBusAddress.Session);

    public DesktopSession Desktop { get; }
    public Network Network { get; }
    public RadioBlocks Radios { get; }
    public Bluetooth Bluetooth { get; }
    public PowerModes Power { get; }
    public Backlight Screen { get; }
    public Displays Displays { get; }
    public VolumeControl Microphone { get; } = new("source");

    /// <summary>A switch changed, here or elsewhere; often several times in a row.</summary>
    public event Action? Changed;

    /// <summary>The PC woke up from sleep.</summary>
    public event Action? Woke;

    public Machine()
    {
        Desktop = new(Session);
        Network = new(_system);
        Radios = new(Session);
        Bluetooth = new(_system, Radios);
        Power = new(_system);
        Screen = new(_system);
        Displays = new(Session);
        Network.Changed += () => Changed?.Invoke();
        Radios.Changed += () => Changed?.Invoke();
        Bluetooth.Changed += () => Changed?.Invoke();
        Power.Changed += () => Changed?.Invoke();
        Screen.Changed += () => Changed?.Invoke();
        Displays.Changed += () => Changed?.Invoke();
    }

    /// <summary>The page with the switches opened. Linux tells about every change already.</summary>
    public void Look() { }

    /// <summary>Listens for changes from now on; nothing polls.</summary>
    public async Task StartAsync()
    {
        Screen.Watch();
        var sleep = new MatchRule { Type = MessageType.Signal, Interface = "org.freedesktop.login1.Manager", Member = "PrepareForSleep", Path = "/org/freedesktop/login1" };
        foreach (var watch in new Func<Task>[]
        {
            () => _system.WatchAsync(sleep, static r => r.ReadBool(), falling =>
            {
                if (!falling)
                {
                    Woke?.Invoke();
                }
            }),
            Network.WatchAsync, Bluetooth.WatchAsync, Power.WatchAsync, Radios.WatchAsync, Displays.WatchAsync,
        })
        {
            try
            {
                await watch();
            }
            catch (Exception e) when (Bus.IsRefusal(e) || e is IOException)
            {
                Console.Error.WriteLine($"IslandX: some switches aren't watched ({e.Message}).");
            }
        }
    }

    public void Dispose()
    {
        Screen.Dispose();
        Microphone.Dispose();
        Session.Dispose();
        _system.Dispose();
    }
}
