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
