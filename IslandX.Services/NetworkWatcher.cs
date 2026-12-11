using Windows.Networking.Connectivity;

namespace IslandX.Services;

/// <summary>
/// Whether the PC can reach the internet, as Windows judges it for its own network icon, and the
/// network's name. <see cref="Changed"/> comes from Windows' NetworkStatusChanged event; it fires
/// several times while a connection changes, so read the state once things have settled.
/// </summary>
public sealed class NetworkWatcher : IDisposable
{
    /// <summary>Something about the connection changed. Raised on a background thread.</summary>
    public event Action? Changed;

    public NetworkWatcher() => NetworkInformation.NetworkStatusChanged += OnChanged;

    void OnChanged(object? sender) => Changed?.Invoke();

    /// <summary>Online, and the connection's name (a Wi-Fi network's is its name); "" when offline.</summary>
    public static (bool Online, string Name) Read()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null || profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.InternetAccess)
            {
                return (false, "");
            }
            return (true, profile.ProfileName ?? ""); // A Wi-Fi profile is named after its network; reading the SSID itself needs location access.
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return (true, ""); // Unknown: never claim the PC is offline on a failed read.
        }
    }

    public void Dispose() => NetworkInformation.NetworkStatusChanged -= OnChanged;
}
