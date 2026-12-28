using System.Globalization;
using System.Security;
using System.Text.Json;

namespace IslandX.Core;

/// <summary>What a Mac music player answered.</summary>
public sealed record MacTrack(bool IsPlaying, string Title, string Artist, TimeSpan Length, TimeSpan Position, string Id, string Picture);

/// <summary>Understands what macOS's own commands print, and its names for keys and apps. Plain text in and out, so it is tested on every system.</summary>
public static class MacStatus
{
    /// <summary>The Wi-Fi adapter ("en0") in "networksetup -listallhardwareports", or null.</summary>
    public static string? WifiDevice(string ports)
    {
        var lines = ports.Split('\n').Select(l => l.Trim()).ToList();
        int at = lines.FindIndex(l => l is "Hardware Port: Wi-Fi" or "Hardware Port: AirPort");
        const string Device = "Device: ";
        return at >= 0 && at + 1 < lines.Count && lines[at + 1].StartsWith(Device, StringComparison.Ordinal) ? lines[at + 1][Device.Length..] : null;
    }

    /// <summary>The network in "networksetup -getairportnetwork"; "" when there is none, or macOS doesn't say (from version 15 on).</summary>
    public static string WifiName(string answer)
    {
        const string Before = "Current Wi-Fi Network: ";
        return answer.StartsWith(Before, StringComparison.Ordinal) ? answer[Before.Length..].Trim() : "";
    }

    /// <summary>The Bluetooth part of "system_profiler SPBluetoothDataType -json". Null without Bluetooth.</summary>
    public static BluetoothState? Bluetooth(string json)
    {
        try
        {
            using var all = JsonDocument.Parse(json);
            if (!all.RootElement.TryGetProperty("SPBluetoothDataType", out var parts) || parts.GetArrayLength() == 0
                || !parts[0].TryGetProperty("controller_properties", out var controller) || Text(controller, "controller_state") is not { Length: > 0 } state)
            {
                return null;
            }
            var devices = new List<BluetoothDevice>();
            foreach (var (list, connected) in new[] { ("device_connected", true), ("device_not_connected", false) })
            {
                if (!parts[0].TryGetProperty(list, out var group))
                {
                    continue;
                }
                foreach (var device in group.EnumerateArray().SelectMany(d => d.EnumerateObject()))
                {
                    devices.Add(new(Text(device.Value, "device_address"), device.Name, connected, Battery(device.Value)));
                }
            }
            return new(state == "attrib_on", [.. devices.OrderByDescending(d => d.Connected).ThenBy(d => d.Name)]);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Of earphones with two batteries, the emptier one; not that of their case.</summary>
    static int? Battery(JsonElement device)
    {
        int? least = null;
        foreach (string name in new[] { "device_batteryLevelMain", "device_batteryLevel", "device_batteryLevelLeft", "device_batteryLevelRight" })
        {
            if (int.TryParse(Text(device, name).TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out int percent))
            {
                least = Math.Min(least ?? 100, percent);
            }
        }
        return least;
    }

    static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ToString() : "";

    /// <summary>A player's answer, one line each: state, title, artist, length, position, id, picture. Null when it plays nothing.</summary>
    /// <param name="milliseconds">Spotify tells a song's length so; Music in seconds.</param>
    public static MacTrack? Playing(string answer, bool milliseconds)
    {
        var f = answer.Split('\n');
        if (f.Length < 7 || (f[1].Length == 0 && f[2].Length == 0))
        {
            return null;
        }
        // AppleScript writes numbers as the user's region does: "215,4".
        double Number(string text) => double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && n is > 0 and < 1e9 ? n : 0;
        return new(f[0] == "playing", f[1].Trim(), f[2].Trim(), TimeSpan.FromSeconds(Number(f[3]) / (milliseconds ? 1000 : 1)), TimeSpan.FromSeconds(Number(f[4])), f[5], f[6]);
    }

    /// <summary>
    /// The app the user knows, for one that records: a browser records from a helper ("com.google.Chrome.helper").
    /// Null for macOS's own services, such as listening for "Hey Siri".
    /// </summary>
    public static string? OwnerApp(string bundleId)
    {
        if (bundleId.StartsWith("com.apple.WebKit", StringComparison.Ordinal))
        {
            return "com.apple.Safari";
        }
        int helper = bundleId.IndexOf(".helper", StringComparison.OrdinalIgnoreCase);
        string id = helper > 0 ? bundleId[..helper] : bundleId;
        return id.Length == 0 || id.StartsWith("com.apple.", StringComparison.Ordinal) && id is not ("com.apple.FaceTime" or "com.apple.VoiceMemos" or "com.apple.QuickTimePlayerX" or "com.apple.Safari") ? null : id;
    }

    /// <summary>The file that makes macOS start IslandX at login.</summary>
    /// <param name="program">".../IslandX.app/Contents/MacOS/islandx": then the app is opened, else the program itself.</param>
    public static string LaunchAgent(string label, string program)
    {
        const string Inside = ".app/Contents/MacOS/";
        int at = program.IndexOf(Inside, StringComparison.Ordinal);
        string[] command = at > 0 ? ["/usr/bin/open", "-g", program[..(at + ".app".Length)]] : [program];
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
                <key>Label</key>
                <string>{label}</string>
                <key>ProgramArguments</key>
                <array>
            {string.Join('\n', command.Select(c => $"        <string>{SecurityElement.Escape(c)}</string>"))}
                </array>
                <key>RunAtLoad</key>
                <true/>
            </dict>
            </plist>

            """;
    }

    /// <summary>A Mac's number for a key, by its place on the keyboard. Null for those a Mac doesn't have.</summary>
    public static uint? KeyCode(int virtualKey) => virtualKey switch
    {
        0x20 => 49, // Space.
        'A' => 0, 'B' => 11, 'C' => 8, 'D' => 2, 'E' => 14, 'F' => 3, 'G' => 5, 'H' => 4, 'I' => 34, 'J' => 38, 'K' => 40, 'L' => 37, 'M' => 46,
        'N' => 45, 'O' => 31, 'P' => 35, 'Q' => 12, 'R' => 15, 'S' => 1, 'T' => 17, 'U' => 32, 'V' => 9, 'W' => 13, 'X' => 7, 'Y' => 16, 'Z' => 6,
        '0' => 29, '1' => 18, '2' => 19, '3' => 20, '4' => 21, '5' => 23, '6' => 22, '7' => 26, '8' => 28, '9' => 25,
        0x70 => 122, 0x71 => 120, 0x72 => 99, 0x73 => 118, 0x74 => 96, 0x75 => 97, 0x76 => 98, 0x77 => 100, 0x78 => 101, 0x79 => 109, 0x7A => 103, 0x7B => 111,
        _ => null,
    };
}
