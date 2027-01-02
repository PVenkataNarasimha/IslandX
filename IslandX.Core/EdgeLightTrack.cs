namespace IslandX.Core;

/// <summary>
/// Where the edge light is at a moment, on an island that hangs from the top of the screen. Its outline runs down
/// the left side, along the bottom and up the right side, a line <c>inset</c> inside the edge; there is no light
/// along the screen's edge. Distances are measured along that line, from its top left end. An island that floats
/// has its light all around: from the middle of its top to the left, and back there.
/// </summary>
public static class EdgeLightTrack
{
    /// <summary>How long the fade at the end of a showing takes.</summary>
    public const double FadeSeconds = 0.35;

    /// <summary>One pass of the light, as on Windows.</summary>
    public static double PassSeconds(EdgeLightSpeed speed) => speed switch { EdgeLightSpeed.Slow => 4.5, EdgeLightSpeed.Fast => 1.8, _ => 3.0 };

    /// <summary>One showing (on events): Twin comets and Breathe go there and back.</summary>
    public static double ShowSeconds(EdgeLightStyle style, EdgeLightSpeed speed) => PassSeconds(speed) * (style == EdgeLightStyle.Comet ? 1 : 2);

    /// <summary>Brightness while a showing ends: 1, then down to 0 over <see cref="FadeSeconds"/>.</summary>
    public static double Fade(double seconds, double show) => Math.Clamp(1 - (seconds - show) / FadeSeconds, 0, 1);

    /// <summary>The outline's length for an island <paramref name="w"/> by <paramref name="h"/> with bottom corners of radius <paramref name="r"/>.</summary>
    public static double Length(double w, double h, double r, double inset, bool floats = false)
    {
        if (floats)
        {
            r = Math.Min(r, h / 2); // Half of it is a hanging island as high as its lower half, and the same above.
            return 2 * Length(w, h / 2, r, inset);
        }
        var (side, arc, bottom) = Parts(w, h, ref r, inset);
        return 2 * side + 2 * arc + bottom;
    }

    /// <summary>The point <paramref name="s"/> along the outline (clamped to it).</summary>
    public static (double X, double Y) At(double s, double w, double h, double r, double inset, bool floats = false)
    {
        if (floats)
        {
            r = Math.Min(r, h / 2);
            double half = Length(w, h / 2, r, inset);
            s = Math.Clamp(s, 0, 2 * half);
            if (s < half / 2 || s > 1.5 * half)
            {
                // The upper half, upside down: its light runs from right to left through the top's middle.
                var (ux, uy) = At(s < half / 2 ? half / 2 - s : 2.5 * half - s, w, h / 2, r, inset);
                return (ux, h / 2 - uy);
            }
            var (x, y) = At(s - half / 2, w, h / 2, r, inset);
            return (x, h / 2 + y);
        }
        var (side, arc, bottom) = Parts(w, h, ref r, inset);
        double rr = Math.Max(0, r - inset);
        s = Math.Clamp(s, 0, 2 * side + 2 * arc + bottom);
        if (s <= side)
        {
            return (inset, s);
        }
        s -= side;
        if (s <= arc)
        {
            double a = rr > 0 ? s / rr : 0; // Bottom left corner, from pointing left to pointing down.
            return (r - rr * Math.Cos(a), h - r + rr * Math.Sin(a));
        }
        s -= arc;
        if (s <= bottom)
        {
            return (r + s, h - inset);
        }
        s -= bottom;
        if (s <= arc)
        {
            double a = rr > 0 ? s / rr : 0; // Bottom right corner, from pointing down to pointing right.
            return (w - r + rr * Math.Sin(a), h - r + rr * Math.Cos(a));
        }
        s -= arc;
        return (w - inset, Math.Max(0, h - r - s));
    }

    /// <summary>
    /// What is lit <paramref name="seconds"/> after the light started, on an outline <paramref name="length"/> long:
    /// the stretches (from, to) and their brightness, 0 to 1. It repeats for as long as it is asked.
    /// </summary>
    public static (IReadOnlyList<(double From, double To)> Lit, double Brightness) Frame(EdgeLightStyle style, EdgeLightSpeed speed, double seconds, double length)
    {
        double pass = PassSeconds(speed);
        seconds = Math.Max(0, seconds);
        // Twin comets and Breathe: there and back, slow at both ends.
        double back = seconds % (2 * pass) / pass;
        double eased = (1 - Math.Cos(Math.PI * (back > 1 ? 2 - back : back))) / 2;
        switch (style)
        {
            case EdgeLightStyle.Breathe:
                return ([(0, length)], 0.15 + 0.85 * eased);
            case EdgeLightStyle.TwinComets:
            {
                // Two lights from the top corners meet at the bottom middle.
                double half = length / 2, lit = 0.4 * half, head = eased * half, tail = Math.Max(0, head - lit);
                return (head <= 0 ? [] : [(tail, head), (length - head, length - tail)], 1);
            }
            default:
            {
                // One light runs in at the top left and out at the top right.
                double lit = 0.24 * length, head = seconds % pass / pass * (length + lit);
                double from = Math.Clamp(head - lit, 0, length), to = Math.Clamp(head, 0, length);
                return (to > from ? [(from, to)] : [], 1);
            }
        }
    }

    static (double Side, double Arc, double Bottom) Parts(double w, double h, ref double r, double inset)
    {
        r = Math.Clamp(r, 0, Math.Max(0, Math.Min(w / 2, h)));
        double rr = Math.Max(0, r - inset);
        return (Math.Max(0, h - r), Math.PI * rr / 2, Math.Max(0, w - 2 * r));
    }
}
