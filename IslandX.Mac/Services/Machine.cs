using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>The Mac's switches and what it tells. Use it on the UI thread.</summary>
sealed class Machine : IDisposable
{
    public DesktopSession Desktop { get; } = new();
    public Network Network { get; } = new();
    public RadioBlocks Radios { get; } = new();
    public Bluetooth Bluetooth { get; } = new();
    public PowerModes Power { get; } = new();
    public Backlight Screen { get; } = new();
    public VolumeControl Microphone { get; } = new("source");

    /// <summary>A switch changed, here or elsewhere; often several times in a row.</summary>
    public event Action? Changed;

    /// <summary>The Mac woke up from sleep.</summary>
    public event Action? Woke;

    public Machine()
    {
        Network.Changed += () => Changed?.Invoke();
        Bluetooth.Changed += () => Changed?.Invoke();
    }

    /// <summary>The page with the switches opened: macOS doesn't tell about these, so they are read then.</summary>
    public void Look()
    {
        Screen.Read();
        _ = Bluetooth.ReadAsync();
    }

    public Task StartAsync()
    {
        using var pool = new ObjC.Pool();
        Network.Watch();
        nint center = ObjC.Call(ObjC.Call(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "notificationCenter");
        ObjC.Call(center, "addObserverForName:object:queue:usingBlock:", ObjC.String("NSWorkspaceDidWakeNotification"), 0, ObjC.Call(ObjC.Class("NSOperationQueue"), "mainQueue"), ObjC.Block(_ => Woke?.Invoke()));
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        Network.Dispose();
        Microphone.Dispose();
    }
}

/// <summary>Wi-Fi: switched on, and the network it is connected to ("" when macOS doesn't tell).</summary>
sealed record WifiState(bool On, string Connected);

/// <summary>Whether the Mac is online, and the Wi-Fi switch, with macOS's own command networksetup.</summary>
sealed class Network : IDisposable
{
    const string Tool = "/usr/sbin/networksetup";

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;

    /// <summary>Something about the network changed; often several times in a row.</summary>
    public event Action? Changed;

    public void Watch() => NetworkChange.NetworkAddressChanged += OnChange;

    void OnChange(object? sender, EventArgs e) => _ui.Post(_ => Changed?.Invoke(), null);

    /// <summary>Whether the Mac is online: an adapter with an address and a way out.</summary>
    public Task<(bool Online, string Name)?> ReadAsync() => Task.Run<(bool, string)?>(() =>
    {
        try
        {
            return (NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && n.GetIPProperties() is var ip && ip.GatewayAddresses.Count > 0 && ip.UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork || !a.Address.IsIPv6LinkLocal)), "");
        }
        catch (NetworkInformationException)
        {
            return null; // It changed while it was read.
        }
    });

    static async Task<string?> DeviceAsync() => MacStatus.WifiDevice((await Command.RunAsync(Tool, "-listallhardwareports")).Output);

    /// <summary>Null when the Mac has no Wi-Fi.</summary>
    public static async Task<WifiState?> WifiAsync()
    {
        if (await DeviceAsync() is not { } device)
        {
            return null;
        }
        bool on = (await Command.RunAsync(Tool, "-getairportpower", device)).Output.TrimEnd().EndsWith("On", StringComparison.Ordinal);
        return new WifiState(on, on ? MacStatus.WifiName((await Command.RunAsync(Tool, "-getairportnetwork", device)).Output) : "");
    }

    /// <summary>Null when it worked, else why not.</summary>
    public static async Task<string?> SetWifiAsync(bool on) =>
        await DeviceAsync() is { } device ? (await Command.RunAsync(Tool, "-setairportpower", device, on ? "on" : "off")).Error : "no Wi-Fi";

    /// <summary>None: see <see cref="Os.ListsNetworks"/>.</summary>
    public static Task<IReadOnlyList<WifiNetwork>> NetworksAsync(bool scan) => Task.FromResult<IReadOnlyList<WifiNetwork>>([]);

    public static Task<string?> ConnectAsync(WifiNetwork network) => Task.FromResult<string?>("Choose it in macOS's settings.");

    public void Dispose() => NetworkChange.NetworkAddressChanged -= OnChange;
}

/// <summary>macOS has no airplane mode.</summary>
sealed class RadioBlocks
{
    public Task<bool?> AirplaneModeAsync() => Task.FromResult<bool?>(null);

    public Task<string?> SetAirplaneModeAsync(bool on) => Task.FromResult<string?>("macOS has no airplane mode.");
}

/// <summary>Only an administrator may change a Mac's power mode.</summary>
sealed class PowerModes
{
    public Task<(string Current, IReadOnlyList<string> All)?> ReadAsync() => Task.FromResult<(string, IReadOnlyList<string>)?>(null);

    public Task<string?> SetAsync(string mode) => Task.FromResult<string?>("Change it in macOS's settings.");
}

/// <summary>
/// The paired Bluetooth devices and the switch. Read with macOS's own report, which needs no permission; at the
/// first switch or connection macOS asks the user whether IslandX may use Bluetooth.
/// </summary>
sealed partial class Bluetooth
{
    bool _reading;

    /// <summary>Null without Bluetooth, and until it has been read.</summary>
    public BluetoothState? Current { get; private set; }

    /// <summary>Something else was read than before.</summary>
    public event Action? Changed;

    /// <summary>macOS doesn't tell: never raised.</summary>
    public event Action<string, bool>? DeviceChanged { add { } remove { } }

    public async Task ReadAsync()
    {
        if (_reading)
        {
            return;
        }
        _reading = true;
        var now = MacStatus.Bluetooth((await Command.RunAsync("/usr/sbin/system_profiler", "SPBluetoothDataType", "-json")).Output);
        _reading = false;
        bool same = now?.On == Current?.On && (now?.Devices ?? []).SequenceEqual(Current?.Devices ?? []);
        Current = now;
        if (!same)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Null when it worked, else why not.</summary>
    public async Task<string?> SetOnAsync(bool on)
    {
        IOBluetoothPreferenceSetControllerPowerState(on ? 1 : 0);
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(500);
            await ReadAsync();
            if (Current?.On == on)
            {
                return null;
            }
        }
        return "macOS didn't switch it. IslandX needs Bluetooth under Privacy & Security.";
    }

    /// <summary>Null when it worked, else why not (mostly: the device is off or far away).</summary>
    public async Task<string?> SetConnectedAsync(BluetoothDevice device, bool connected)
    {
        int error = await Task.Run(() =>
        {
            using var pool = new ObjC.Pool();
            nint d = ObjC.Call(ObjC.Class("IOBluetoothDevice"), "deviceWithAddressString:", ObjC.String(device.Path));
            return d == 0 ? -1 : (int)ObjC.Call(d, connected ? "openConnection" : "closeConnection");
        });
        await Task.Delay(500);
        await ReadAsync();
        return error == 0 ? null : $"error {error}";
    }

    [LibraryImport("/System/Library/Frameworks/IOBluetooth.framework/IOBluetooth")]
    private static partial void IOBluetoothPreferenceSetControllerPowerState(int on);
}

/// <summary>The built-in screen's brightness, through the library macOS's own brightness slider uses.</summary>
sealed partial class Backlight
{
    /// <summary>Null on a Mac without a built-in screen.</summary>
    public int? Percent { get; private set; }

    /// <summary>macOS shows its own message for the keys: never raised.</summary>
    public event Action? Changed { add { } remove { } }

    public void Read()
    {
        try
        {
            Percent = DisplayServicesGetBrightness(CGMainDisplayID(), out float level) == 0 ? (int)Math.Round(level * 100) : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Percent = null; // Apple took it away: the slider isn't shown.
        }
    }

    public void Set(int percent)
    {
        Percent = percent;
        DisplayServicesSetBrightness(CGMainDisplayID(), percent / 100f);
    }

    const string Library = "/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices";

    [LibraryImport(Library)]
    private static partial int DisplayServicesGetBrightness(uint display, out float level);

    [LibraryImport(Library)]
    private static partial int DisplayServicesSetBrightness(uint display, float level);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial uint CGMainDisplayID();
}
