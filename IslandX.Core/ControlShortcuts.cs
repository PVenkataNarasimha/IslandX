namespace IslandX.Core;

/// <summary>A Controls-page button that opens a Windows page or tool. Never a switch: Windows gives apps no API for these.</summary>
public sealed record ControlShortcut(string Id, string Name, string Glyph, string Target);

/// <summary>Every shortcut the Controls page can show, and the user's chosen order.</summary>
public static class ControlShortcuts
{
    public static readonly IReadOnlyList<ControlShortcut> All =
    [
        new("airplane", "Airplane mode", "", "ms-settings:network-airplanemode"),
        new("wifi", "Wi-Fi networks", "", "ms-settings:network-wifi"),
        new("bluetooth", "Bluetooth devices", "", "ms-settings:bluetooth"),
        new("vpn", "VPN", "", "ms-settings:network-vpn"),
        new("hotspot", "Mobile hotspot", "", "ms-settings:network-mobilehotspot"),
        new("ethernet", "Ethernet", "", "ms-settings:network-ethernet"),
        new("nightlight", "Night light", "\uE706", "ms-settings:nightlight"),
        new("display", "Displays", "", "ms-settings:display"),
        new("refresh", "Refresh rate", "", "ms-settings:display-advanced"),
        new("sound", "Sound devices", "", "ms-settings:sound"),
        new("power", "Power mode", "", "ms-settings:powersleep"),
        new("batterysaver", "Battery saver", "", "ms-settings:batterysaver"),
        new("dnd", "Windows Do not disturb", "", "ms-settings:notifications"),
        new("snip", "Screen snip", "", "ms-screenclip:"),
        new("startup", "Startup apps", "", "ms-settings:startupapps"),
        new("settings", "Settings", "", "ms-settings:"),
        new("taskmgr", "Task Manager", "", "taskmgr.exe"),
        new("explorer", "File Explorer", "", "explorer.exe"),
    ];

    public static readonly IReadOnlyList<string> Default =
        ["airplane", "nightlight", "dnd", "vpn", "hotspot", "snip", "taskmgr", "settings"];

    /// <summary>The default before 0.16 (Sound, Power and Battery saver are tiles or sliders now).</summary>
    public static readonly IReadOnlyList<string> OldDefault =
        ["airplane", "nightlight", "vpn", "hotspot", "sound", "power", "batterysaver", "snip", "taskmgr", "settings"];

    public static ControlShortcut? Find(string id) => All.FirstOrDefault(s => s.Id == id);

    /// <summary>The ids in order, unknown and repeated ones dropped (settings from another version).</summary>
    public static List<string> Clean(IEnumerable<string>? ids) =>
        (ids ?? Default).Where(id => Find(id) is not null).Distinct().ToList();
}
