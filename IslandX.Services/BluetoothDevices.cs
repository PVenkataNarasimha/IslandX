using Windows.Devices.Enumeration;

namespace IslandX.Services;

public sealed record BluetoothDeviceInfo(string Name, bool Connected);

/// <summary>
/// Paired Bluetooth devices and whether each is connected (Windows.Devices.Enumeration,
/// association endpoints). Windows has no public API that tells an app to connect a
/// paired headset or speaker, so connecting is left to Windows' own device page.
/// </summary>
public static class BluetoothDevices
{
    // Classic Bluetooth and Bluetooth LE protocol ids.
    internal const string Selector =
        "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")" +
        " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";
    internal const string IsConnected = "System.Devices.Aep.IsConnected";

    public static async Task<IReadOnlyList<BluetoothDeviceInfo>> PairedAsync()
    {
        try
        {
            var found = await DeviceInformation.FindAllAsync(Selector, [IsConnected], DeviceInformationKind.AssociationEndpoint);
            return [.. found
                .Where(d => !string.IsNullOrWhiteSpace(d.Name))
                .GroupBy(d => d.Name) // A device paired over both protocols shows once.
                .Select(g => new BluetoothDeviceInfo(g.Key, g.Any(d => d.Properties.TryGetValue(IsConnected, out var c) && c is true)))
                .OrderByDescending(d => d.Connected)
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }
}
