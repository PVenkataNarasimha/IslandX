using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace IslandX.Services;

/// <summary>A network from the last scan. <paramref name="Known"/>: Windows has a saved profile for it.</summary>
public sealed record WiFiNetwork(string Ssid, int Bars, bool Secured, bool Connected, bool Known);

/// <summary>
/// Nearby Wi-Fi networks, connect and disconnect (Windows.Devices.WiFi, documented).
/// Windows refuses when "Let apps control device radios"/Wi-Fi access is off, and
/// since Windows 11 24H2 scan results need location access for the app.
/// Turning the radio itself on or off is <see cref="RadioSwitches"/>.
/// </summary>
public sealed class WiFiNetworks
{
    readonly WiFiAdapter _adapter;
    readonly Dictionary<string, WiFiAvailableNetwork> _found = [];

    WiFiNetworks(WiFiAdapter adapter) => _adapter = adapter;

    /// <summary>Null with a reason when Windows refuses access or there is no Wi-Fi adapter.</summary>
    public static async Task<(WiFiNetworks? Networks, string? Problem)> OpenAsync()
    {
        try
        {
            if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed)
            {
                return (null, "Windows doesn't let IslandX use Wi-Fi. Allow it in Settings > Privacy > Radios and Location.");
            }
            var adapters = await WiFiAdapter.FindAllAdaptersAsync();
            return adapters.Count == 0 ? (null, "No Wi-Fi adapter found.") : (new WiFiNetworks(adapters[0]), null);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return (null, "Windows refused access to Wi-Fi: " + e.Message);
        }
    }

    /// <summary>The SSID the adapter is connected to, or null.</summary>
    public async Task<string?> ConnectedSsidAsync()
    {
        try
        {
            var profile = await _adapter.NetworkAdapter.GetConnectedProfileAsync();
            if (profile is null)
            {
                return null;
            }
            return profile.IsWlanConnectionProfile ? profile.WlanConnectionProfileDetails.GetConnectedSsid() : profile.ProfileName;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>Scans (takes a few seconds) and returns one entry per name, strongest first, connected first.</summary>
    public async Task<IReadOnlyList<WiFiNetwork>> ScanAsync()
    {
        try
        {
            await _adapter.ScanAsync();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // The radio is off or the scan was refused: use the last report, if any.
        }
        string? connected = await ConnectedSsidAsync();
        var saved = SavedProfileNames();
        _found.Clear();
        foreach (var n in _adapter.NetworkReport.AvailableNetworks)
        {
            if (n.Ssid.Length == 0)
            {
                continue; // Hidden network: Windows' own page handles those.
            }
            if (!_found.TryGetValue(n.Ssid, out var best) || n.NetworkRssiInDecibelMilliwatts > best.NetworkRssiInDecibelMilliwatts)
            {
                _found[n.Ssid] = n;
            }
        }
        return [.. _found.Values
            .Select(n => new WiFiNetwork(n.Ssid, n.SignalBars,
                n.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None),
                n.Ssid == connected, n.Ssid == connected || saved.Contains(n.Ssid)))
            .OrderByDescending(n => n.Connected)
            .ThenByDescending(n => n.Bars)
            .ThenBy(n => n.Ssid, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Connects to a network from the last scan. Returns null on success, else why it failed.</summary>
    public async Task<string?> ConnectAsync(string ssid, string? password)
    {
        if (!_found.TryGetValue(ssid, out var network))
        {
            return "The network is no longer in range.";
        }
        try
        {
            var result = password is null
                ? await _adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic)
                : await _adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });
            return result.ConnectionStatus switch
            {
                WiFiConnectionStatus.Success => null,
                WiFiConnectionStatus.InvalidCredential => "Wrong password.",
                WiFiConnectionStatus.NetworkNotAvailable => "The network is no longer in range.",
                WiFiConnectionStatus.AccessRevoked => "Windows refused: Wi-Fi access is off for IslandX.",
                WiFiConnectionStatus.Timeout => "The network didn't answer in time.",
                WiFiConnectionStatus.UnsupportedAuthenticationProtocol => "This network's sign-in type isn't supported here. Use Windows' Wi-Fi settings.",
                _ => "Couldn't connect.",
            };
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            return "Couldn't connect: " + e.Message;
        }
    }

    public void Disconnect() => _adapter.Disconnect();

    /// <summary>Names of the Wi-Fi profiles Windows has saved (they connect without a password).</summary>
    static HashSet<string> SavedProfileNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var p in NetworkInformation.GetConnectionProfiles())
            {
                if (p.IsWlanConnectionProfile)
                {
                    names.Add(p.ProfileName);
                }
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // Unknown: the password box shows for secured networks, and a saved one still connects.
        }
        return names;
    }
}
