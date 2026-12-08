namespace IslandX.Core;

/// <summary>How the island sits at the top of the screen.</summary>
public enum IslandShape
{
    /// <summary>Grows out of the top edge: flat top, rounded bottom, curved shoulders where it meets the edge.</summary>
    Notch,

    /// <summary>A pill floating just below the top edge.</summary>
    Island,

    /// <summary>A slim bar along the top edge; it widens for activities and opens on hover or click.</summary>
    Line,
}

/// <summary>Where the idle clock's pieces sit in the closed island.</summary>
public enum IdleLayout
{
    /// <summary>Time on the left, battery or weather on the right: the middle stays clear.</summary>
    Corners,

    /// <summary>Date on the left, the time in the middle, weather on the right.</summary>
    Center,
}

/// <summary>How "Your message" enters the island.</summary>
public enum MessageAnimation { Slide, Fade, TypeOn, Scroll, Pulse }

/// <summary>The message's colour: one colour, or a gradient from it to a partner hue.</summary>
public enum MessageFinish { Solid, Gradient }

/// <summary>Pure helpers for "Your message" and the greeting (tested).</summary>
public static class IslandText
{
    public const int MessageMaxLength = 60;
    public const int NameMaxLength = 30;

    /// <summary>One line, trimmed, at most <paramref name="max"/> characters (control characters removed).</summary>
    public static string OneLine(string? text, int max)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c)).ToArray();
        string s = new string(chars).Trim();
        return s.Length > max ? s[..max].TrimEnd() : s;
    }

    /// <summary>"Good morning, Alex!" or "Good morning!" when no name is set.</summary>
    public static string Greeting(int hour, string? name)
    {
        string part = hour switch
        {
            < 5 => "Good night",
            < 12 => "Good morning",
            < 17 => "Good afternoon",
            < 22 => "Good evening",
            _ => "Good night",
        };
        string n = OneLine(name, NameMaxLength);
        return n.Length > 0 ? $"{part}, {n}!" : $"{part}!";
    }

    /// <summary>
    /// The gradient's second colour: the same colour turned 70° round the colour wheel
    /// (teal becomes violet, orange becomes pink). #RRGGBB in, #RRGGBB out.
    /// </summary>
    public static string PartnerColor(string hex)
    {
        if (!Values.IsValid(hex))
        {
            return "#FFFFFF";
        }
        string h = hex.Length == 9 ? hex[3..] : hex[1..];
        double r = Convert.ToInt32(h[..2], 16) / 255.0, g = Convert.ToInt32(h[2..4], 16) / 255.0, b = Convert.ToInt32(h[4..6], 16) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        double hue = 0, sat = 0;
        if (d > 1e-9)
        {
            sat = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            hue = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            hue *= 60;
        }
        else
        {
            return l > 0.5 ? "#9AA4B2" : "#FFFFFF"; // Grey or white: fade toward a soft grey instead.
        }
        hue = (hue + 70) % 360;
        double c = (1 - Math.Abs(2 * l - 1)) * sat, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = l - c / 2;
        (double r2, double g2, double b2) = hue switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return $"#{To(r2 + m)}{To(g2 + m)}{To(b2 + m)}";

        static string To(double v) => ((int)Math.Round(Math.Clamp(v, 0, 1) * 255)).ToString("X2");
    }
}

/// <summary>How the edge light moves along the island's outline.</summary>
public enum EdgeLightStyle
{
    /// <summary>One light travels along the outline.</summary>
    Comet,

    /// <summary>Two lights meet at the bottom, then return.</summary>
    TwinComets,

    /// <summary>The whole outline glows softly in and out.</summary>
    Breathe,
}

public enum EdgeLightSpeed { Slow, Normal, Fast }

/// <summary>When the edge light runs.</summary>
public enum EdgeLightWhen
{
    /// <summary>For a few seconds on activities and hover, then it fades out (no cost while idle).</summary>
    OnEvents,

    /// <summary>All the time the island is on screen (costs some CPU: the island is redrawn about 30 times a second).</summary>
    Always,
}

/// <summary>How much of the island shows while nothing happens.</summary>
public enum IslandPresence
{
    /// <summary>The island as chosen (Notch, Island or Line).</summary>
    Normal,

    /// <summary>Just a small arrow at the top: hover to peek, click to open.</summary>
    Minimal,

    /// <summary>Nothing on screen; activities still appear. Open it from the tray or the shortcut.</summary>
    Hidden,
}
