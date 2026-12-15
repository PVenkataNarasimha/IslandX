namespace IslandX.Core;

/// <summary>
/// The colour an album picture lends to the island while its song plays. Works on a tiny copy of the
/// picture (a few hundred pixels are plenty), so it costs nothing to speak of. No Windows types: tested.
/// </summary>
public static class ArtColor
{
    const int Hues = 12;

    /// <summary>The colourful part of the picture must be at least this much of it; a grey cover with a red dot isn't red.</summary>
    const double MinShare = 0.04;

    /// <summary>
    /// The picture's main vivid colour (#RRGGBB), from its pixels as B, G, R, A bytes. Greys, near-black and
    /// see-through pixels don't count. Null for a black-and-white cover: keep the theme's accent then.
    /// </summary>
    public static string? Pick(ReadOnlySpan<byte> bgra)
    {
        Span<double> weight = stackalloc double[Hues], red = stackalloc double[Hues], green = stackalloc double[Hues], blue = stackalloc double[Hues];
        int pixels = bgra.Length / 4, vivid = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            double b = bgra[i] / 255.0, g = bgra[i + 1] / 255.0, r = bgra[i + 2] / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
            if (bgra[i + 3] < 128 || max < 0.2 || d / max < 0.25)
            {
                continue;
            }
            vivid++;
            double hue = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4; // 0..6
            int bin = (int)Math.Round(hue * Hues / 6) % Hues; // Centred, so pure red isn't split over both ends.
            double w = d * d; // Vivid pixels count more than washed-out ones.
            weight[bin] += w;
            red[bin] += r * w;
            green[bin] += g * w;
            blue[bin] += b * w;
        }
        if (pixels == 0 || vivid < pixels * MinShare)
        {
            return null;
        }
        int best = 0;
        for (int i = 1; i < Hues; i++)
        {
            if (weight[i] > weight[best])
            {
                best = i;
            }
        }
        return Hex(red[best] / weight[best], green[best] / weight[best], blue[best] / weight[best]);
    }

    /// <summary>
    /// The colour, made lighter (or darker, on a light background) just enough to read as text:
    /// a contrast of 4.5 to 1, as WCAG asks. Both are #RRGGBB or #AARRGGBB; alpha is ignored.
    /// </summary>
    public static string Readable(string color, string background)
    {
        var (r, g, b) = Rgb(color);
        double back = Luminance(Rgb(background));
        double toward = back < 0.18 ? 1 : 0;
        for (double k = 0; k < 1; k += 0.05)
        {
            var mixed = (R: r + (toward - r) * k, G: g + (toward - g) * k, B: b + (toward - b) * k);
            if (Contrast(Luminance(mixed), back) >= 4.5)
            {
                return Hex(mixed.R, mixed.G, mixed.B);
            }
        }
        return Hex(toward, toward, toward);
    }

    /// <summary>The WCAG contrast ratio of two colours, 1 to 21.</summary>
    public static double Contrast(string a, string b) => Contrast(Luminance(Rgb(a)), Luminance(Rgb(b)));

    static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    static double Luminance((double R, double G, double B) c)
    {
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

        static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    static (double R, double G, double B) Rgb(string hex)
    {
        int rgb = Convert.ToInt32(Values.Valid(hex, "#000000")[^6..], 16);
        return ((rgb >> 16 & 0xFF) / 255.0, (rgb >> 8 & 0xFF) / 255.0, (rgb & 0xFF) / 255.0);
    }

    static string Hex(double r, double g, double b)
    {
        return $"#{To(r)}{To(g)}{To(b)}";

        static string To(double v) => ((int)Math.Round(Math.Clamp(v, 0, 1) * 255)).ToString("X2");
    }
}
