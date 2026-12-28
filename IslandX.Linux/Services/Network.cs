using IslandX.Core;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>Wi-Fi: switched on, and the network it is connected to ("" for none).</summary>
sealed record WifiState(bool On, string Connected);

/// <summary>
/// The network, through NetworkManager: whether the PC is online (it signals changes, nothing polls), and
/// the Wi-Fi switch and networks, with its own command nmcli.
/// </summary>
/// <param name="bus">The system bus.</param>
sealed class Network(Bus bus)
{
    const string Service = "org.freedesktop.NetworkManager", Root = "/org/freedesktop/NetworkManager";

    /// <summary>NM_STATE_CONNECTED_GLOBAL: the internet is reached, not only a router or a sign-in page.</summary>
    const uint ConnectedGlobal = 70;

    /// <summary>Something about the network changed; often several times in a row.</summary>
    public event Action? Changed;

    public Task WatchAsync() => bus.WatchAsync(Bus.Changes(Root), () => Changed?.Invoke());

    /// <summary>Whether the PC is online, and over which connection ("" when unnamed). Null without NetworkManager.</summary>
    public async Task<(bool Online, string Name)?> ReadAsync()
    {
        try
        {
            bool online = (await bus.GetAsync(Service, Root, Service, "State")).GetUInt32() >= ConnectedGlobal;
            string connection = online ? (await bus.GetAsync(Service, Root, Service, "PrimaryConnection")).GetObjectPathAsString() : "/";
            return (online, connection == "/" ? "" : (await bus.GetAsync(Service, connection, Service + ".Connection.Active", "Id")).GetString());
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return null;
        }
    }

    /// <summary>Null when the PC has no Wi-Fi (or no NetworkManager).</summary>
    public static async Task<WifiState?> WifiAsync()
    {
        var devices = await Command.RunAsync("nmcli", "-t", "-f", "TYPE,STATE,CONNECTION", "device");
        var wifi = devices.Output.Split('\n').Select(Nmcli.Fields).Where(f => f.Length >= 3 && f[0] == "wifi").ToList();
        if (wifi.Count == 0)
        {
            return null;
        }
        bool on = (await Command.RunAsync("nmcli", "radio", "wifi")).Output.Trim() == "enabled";
        return new WifiState(on, wifi.FirstOrDefault(f => f[1] == "connected")?[2] ?? "");
    }

    /// <summary>Null when it worked, else why not.</summary>
    public static async Task<string?> SetWifiAsync(bool on) => (await Command.RunAsync("nmcli", "radio", "wifi", on ? "on" : "off")).Error;

    /// <param name="scan">Looks around anew when that is worth it, which takes a few seconds; else what is known already.</param>
    public static async Task<IReadOnlyList<WifiNetwork>> NetworksAsync(bool scan)
    {
        var connections = await Command.RunAsync("nmcli", "-t", "-f", "TYPE,UUID", "connection", "show");
        string[] ids = [.. connections.Output.Split('\n').Select(Nmcli.Fields).Where(f => f.Length >= 2 && f[0] == "802-11-wireless").Select(f => f[1])];
        string saved = ids.Length == 0 ? "" : (await Command.RunAsync("nmcli", ["-t", "-f", "connection.uuid,802-11-wireless.ssid", "connection", "show", .. ids])).Output;
        var list = await Command.RunAsync("nmcli", "-t", "-f", "IN-USE,SIGNAL,SECURITY,SSID", "device", "wifi", "list", "--rescan", scan ? "auto" : "no");
        return Nmcli.Networks(list.Output, Nmcli.Saved(saved));
    }

    /// <summary>Connects to a network that needs no password typed (<see cref="WifiNetwork.IsReady"/>). Null when it worked, else why not.</summary>
    public static async Task<string?> ConnectAsync(WifiNetwork network) => (network.Saved is { } id
        ? await Command.RunAsync("nmcli", "--wait", "25", "connection", "up", "uuid", id)
        : await Command.RunAsync("nmcli", "--wait", "25", "device", "wifi", "connect", network.Name)).Error;
}
