using System.Globalization;
using System.Text.RegularExpressions;

namespace IslandX.Core;

/// <summary>Reads the battery from Linux's /sys/class/power_supply. Takes the folder, so it is testable.</summary>
public static class LinuxBattery
{
    public const string Folder = "/sys/class/power_supply";

    public static BatteryState Read(string folder)
    {
        double now = 0, full = 0, rate = 0;
        int percents = 0, batteries = 0;
        bool charging = false, discharging = false, onAc = false, anyAc = false;
        if (!Directory.Exists(folder))
        {
            return BatteryState.None;
        }
        foreach (string supply in Directory.GetDirectories(folder))
        {
            switch (Value(supply, "type"))
            {
                case "Mains" or "USB":
                    anyAc = true;
                    onAc |= Value(supply, "online") == "1";
                    break;
                // A mouse's or headset's battery also shows up here, with the scope "Device".
                case "Battery" when Value(supply, "scope") != "Device" && Number(supply, "capacity") is { } percent:
                    batteries++;
                    percents += (int)percent;
                    string status = Value(supply, "status");
                    charging |= status == "Charging";
                    discharging |= status == "Discharging";
                    // In watt hours or amp hours, whichever this battery reports; only their ratio is used.
                    now += Number(supply, "energy_now") ?? Number(supply, "charge_now") ?? 0;
                    full += Number(supply, "energy_full") ?? Number(supply, "charge_full") ?? 0;
                    rate += Math.Abs(Number(supply, "power_now") ?? Number(supply, "current_now") ?? 0);
                    break;
            }
        }
        if (batteries == 0)
        {
            return BatteryState.None;
        }
        // Two batteries of different size: by what they hold, not the average of their percents.
        int level = batteries > 1 && full > 0 ? (int)Math.Round(100 * now / full) : percents / batteries;
        bool ac = anyAc ? onAc : !discharging;
        int seconds = discharging && rate > 0 && now > 0 ? (int)Math.Min(now / rate * 3600, 48 * 3600) : -1;
        return new BatteryState(true, ac, charging, false, Math.Clamp(level, 0, 100), seconds);
    }

    static double? Number(string supply, string name) =>
        double.TryParse(Value(supply, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    static string Value(string supply, string name)
    {
        try
        {
            return File.ReadAllText(Path.Combine(supply, name)).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ""; // Not every battery has every file, and reading one can fail while it is unplugged.
        }
    }
}

/// <summary>Understands what pactl (PulseAudio's and PipeWire's command) prints, with LC_ALL=C.</summary>
public static partial class Pactl
{
    /// <summary>0 to 100 and up from "Volume: front-left: 45875 /  70% / -9.29 dB, …": the loudest channel. Null when there is none.</summary>
    public static int? Volume(string? output)
    {
        int? loudest = null;
        foreach (Match m in Percent().Matches(output ?? ""))
        {
            loudest = Math.Max(loudest ?? 0, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        return loudest;
    }

    public static bool Muted(string? output) => (output ?? "").Contains("Mute: yes", StringComparison.Ordinal);

    /// <summary>
    /// Whether a line of "pactl subscribe" can mean another volume: the speakers changed, or another output
    /// became the default. Not the apps' own streams ("sink-input"), which change all the time.
    /// </summary>
    public static bool IsSpeakerEvent(string? line) =>
        line is not null && (line.Contains(" on sink #", StringComparison.Ordinal) || line.Contains(" on server", StringComparison.Ordinal));

    [GeneratedRegex(@"(\d{1,3})%")]
    private static partial Regex Percent();
}

/// <summary>Music players on Linux (MPRIS): their names on the session bus.</summary>
public static class Mpris
{
    public const string Prefix = "org.mpris.MediaPlayer2.";

    /// <summary>"spotify" from "org.mpris.MediaPlayer2.spotify", "firefox" from "org.mpris.MediaPlayer2.firefox.instance_1_42".</summary>
    public static string AppId(string busName)
    {
        string id = busName.StartsWith(Prefix, StringComparison.Ordinal) ? busName[Prefix.Length..] : busName;
        int dot = id.IndexOf(".instance", StringComparison.OrdinalIgnoreCase);
        return dot > 0 ? id[..dot] : id;
    }
}

/// <summary>Understands the counters Linux keeps in /proc, for the system monitor.</summary>
public static class LinuxStats
{
    /// <summary>The processor's time since the PC started, by what it did. Null when the text isn't /proc/stat.</summary>
    public static (long Idle, long Kernel, long User)? Cpu(string procStat)
    {
        var f = Fields(procStat.Split('\n')[0]);
        if (f.Length < 5 || f[0] != "cpu")
        {
            return null;
        }
        // user nice system idle iowait irq softirq steal; "guest" after them is already in user.
        var n = f.Skip(1).Take(8).Select(Number).ToArray();
        long user = n[0] + n[1], idle = n[3] + n.ElementAtOrDefault(4);
        return (idle, n.Sum() - user, user); // Kernel with idle in it, as SystemStats.CpuPercent takes it.
    }

    /// <summary>Memory in use and in all, in bytes, from /proc/meminfo. What programs could still get counts as free.</summary>
    public static (double Used, double Total)? Memory(string meminfo)
    {
        double? Kilobytes(string name) => meminfo.Split('\n').FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.Ordinal)) is { } line ? Number(Fields(line)[1]) : null;
        return Kilobytes("MemTotal") is { } total and > 0 && Kilobytes("MemAvailable") is { } free ? ((total - free) * 1024, total * 1024) : null;
    }

    /// <summary>Bytes received and sent since the start, from /proc/net/dev, over the adapters <paramref name="counts"/> accepts.</summary>
    public static (long Down, long Up) Network(string netDev, Func<string, bool> counts)
    {
        long down = 0, up = 0;
        foreach (string line in netDev.Split('\n'))
        {
            int colon = line.IndexOf(':');
            if (colon < 0 || !counts(line[..colon].Trim()))
            {
                continue;
            }
            var f = Fields(line[(colon + 1)..]);
            if (f.Length >= 9)
            {
                down += Number(f[0]);
                up += Number(f[8]);
            }
        }
        return (down, up);
    }

    /// <summary>How many milliseconds each disk <paramref name="counts"/> accepts has been busy since the start, from /proc/diskstats.</summary>
    public static Dictionary<string, long> Disks(string diskstats, Func<string, bool> counts) =>
        diskstats.Split('\n').Select(Fields).Where(f => f.Length >= 13 && counts(f[2])).ToDictionary(f => f[2], f => Number(f[12]));

    static string[] Fields(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    static long Number(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long n) ? n : 0;
}

/// <summary>The region Ubuntu's Settings chose for measurements, which can be another one than the language's.</summary>
public static class LinuxRegion
{
    /// <summary>False for places that measure in Fahrenheit. <paramref name="variable"/> reads an environment variable.</summary>
    public static bool IsMetric(Func<string, string?> variable)
    {
        string? locale = new[] { "LC_ALL", "LC_MEASUREMENT", "LANG" }.Select(variable).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        string name = (locale ?? "").Split('.', '@')[0]; // "en_IN" from "en_IN.UTF-8".
        int region = name.IndexOf('_');
        try
        {
            return region < 0 || new RegionInfo(name[(region + 1)..]).IsMetric;
        }
        catch (ArgumentException)
        {
            return true; // A region .NET doesn't know.
        }
    }
}

/// <summary>A paired Bluetooth device; its battery in percent when it tells.</summary>
public sealed record BluetoothDevice(string Path, string Name, bool Connected, int? Battery);

/// <summary>Bluetooth is on or off, and the paired devices, connected ones first.</summary>
public sealed record BluetoothState(bool On, IReadOnlyList<BluetoothDevice> Devices);

/// <summary>A Wi-Fi network in reach. <paramref name="Saved"/> is the id of the connection Ubuntu keeps for it, if any.</summary>
public sealed record WifiNetwork(string Name, int Signal, bool Secured, bool Connected, string? Saved)
{
    /// <summary>One click connects: Ubuntu knows the password, or there is none.</summary>
    public bool IsReady => Saved is not null || !Secured;
}

/// <summary>Understands what nmcli (NetworkManager's command) prints with -t: fields between colons, a colon in a name as "\:".</summary>
public static class Nmcli
{
    public static string[] Fields(string line)
    {
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '\\' && i + 1 < line.Length)
            {
                field.Append(line[++i]);
            }
            else if (line[i] == ':')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(line[i]);
            }
        }
        fields.Add(field.ToString());
        return [.. fields];
    }

    /// <summary>
    /// The networks in "IN-USE,SIGNAL,SECURITY,SSID" lines: each name once, by its strongest transmitter,
    /// the connected one first and then the strongest. <paramref name="saved"/>: connection ids by network name.
    /// </summary>
    public static IReadOnlyList<WifiNetwork> Networks(string output, IReadOnlyDictionary<string, string> saved) =>
    [
        .. output.Split('\n').Select(Fields).Where(f => f.Length >= 4 && f[3].Length > 0) // A hidden one has no name.
            .GroupBy(f => f[3])
            .Select(g => new WifiNetwork(g.Key, g.Max(f => int.TryParse(f[1], out int s) ? s : 0), g.Any(f => f[2].Length > 0), g.Any(f => f[0] == "*"), saved.GetValueOrDefault(g.Key)))
            .OrderByDescending(n => n.Connected).ThenByDescending(n => n.Signal),
    ];

    /// <summary>Saved Wi-Fi connections, id by network name, from each one's "connection.uuid" and "802-11-wireless.ssid" lines.</summary>
    public static IReadOnlyDictionary<string, string> Saved(string output)
    {
        var saved = new Dictionary<string, string>();
        string id = "";
        foreach (var line in output.Split('\n').Select(Fields).Where(f => f.Length >= 2))
        {
            if (line[0] == "connection.uuid")
            {
                id = line[1];
            }
            else if (line[0] == "802-11-wireless.ssid" && line[1].Length > 0)
            {
                saved.TryAdd(line[1], id);
            }
        }
        return saved;
    }
}

/// <summary>The built-in screen's brightness, from Linux's /sys/class/backlight.</summary>
public sealed record LinuxBacklight(string Name, int Level, int Most)
{
    public const string Folder = "/sys/class/backlight";

    public int Percent => (int)Math.Round(100.0 * Level / Most);

    /// <summary>The level for a percentage; never 0, which turns some screens off.</summary>
    public int LevelFor(int percent) => Math.Clamp((int)Math.Round(Most * percent / 100.0), 1, Most);

    /// <summary>Null on a PC without a built-in screen. With several drivers for it, the one with the finest steps.</summary>
    public static LinuxBacklight? Read(string folder)
    {
        static int Number(string file) => int.TryParse(File.ReadAllText(file), out int n) ? n : 0;
        try
        {
            return !Directory.Exists(folder) ? null : Directory.GetDirectories(folder)
                .Select(d => new LinuxBacklight(Path.GetFileName(d), Number(Path.Combine(d, "brightness")), Number(Path.Combine(d, "max_brightness"))))
                .Where(b => b.Most > 0).MaxBy(b => b.Most);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null; // The screen's driver is just going away.
        }
    }
}
