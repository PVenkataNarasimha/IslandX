namespace IslandX.Core;

/// <summary>
/// Everything about how the island looks. A theme is what the Themes page
/// saves, imports and exports. Sizes are in DIPs (1/96 inch).
/// </summary>
public sealed class IslandTheme
{
    public const string CustomName = "Custom";

    public string Name { get; set; } = ThemePresets.DefaultName;

    // Size and shape
    public int CompactWidth { get; set; } = 128;
    public int CompactHeight { get; set; } = 34;
    public int ExpandedWidth { get; set; } = 400;
    public int ExpandedHeight { get; set; } = 140;

    /// <summary>Capped at half the height, so 100 always gives a full pill.</summary>
    public int CompactCornerRadius { get; set; } = 100;

    public int ExpandedCornerRadius { get; set; } = 34;

    /// <summary>Space between the island's edge and its content.</summary>
    public int Padding { get; set; } = 28;

    // Colors: #RRGGBB or #AARRGGBB
    public string BackgroundColor { get; set; } = "#FF0B0B0F";
    public bool GradientEnabled { get; set; } = true;
    public string GradientColor { get; set; } = "#FF15151B";

    /// <summary>Degrees: 0 = left to right, 90 = top to bottom.</summary>
    public int GradientAngle { get; set; } = 90;

    /// <summary>Background only; text stays fully opaque. Minimum 10 so the island still takes clicks.</summary>
    public int BackgroundOpacity { get; set; } = 100;

    public string TextColor { get; set; } = "#FFFFFFFF";
    public string SecondaryTextColor { get; set; } = "#A6FFFFFF";
    public string AccentColor { get; set; } = "#FF7C83FF";
    public string BorderColor { get; set; } = "#16FFFFFF";

    /// <summary>Off by default since 0.16 (minimal look): no outline around the island. <see cref="BorderThickness"/> applies only when on.</summary>
    public bool BorderEnabled { get; set; }

    public double BorderThickness { get; set; } = 1;

    /// <summary>The outline actually drawn: 0 while the border is off.</summary>
    public double BorderWidth() => BorderEnabled ? BorderThickness : 0;

    // Effects
    public bool ShadowEnabled { get; set; } = true;
    public int ShadowOpacity { get; set; } = 35;
    public int ShadowBlur { get; set; } = 18;
    public bool GlowEnabled { get; set; }
    public string GlowColor { get; set; } = "#FF7C83FF";
    public int GlowSize { get; set; } = 12;

    /// <summary>Glass: a soft highlight across the top and a brighter top rim, 0-100. 0 for themes saved before it existed.</summary>
    public int GlassSheen { get; set; }

    /// <summary>
    /// Gloss: accent-coloured light glowing in from the top-left corner, with a lit hairline rim
    /// (drawn as part of the effect, not the border), 0-100. 0 (off) for themes saved before it existed.
    /// </summary>
    public int GlossLight { get; set; }

    // Text
    public string FontFamily { get; set; } = "Segoe UI Variable Display";

    /// <summary>1 = normal; scales every text size on the island.</summary>
    public double FontScale { get; set; } = 1.0;

    // Windows

    /// <summary>
    /// macOS-style window buttons: red, yellow and green dots at the top left of the Settings
    /// window, and a red dot for the dashboard's close button. Off for themes saved before it existed.
    /// </summary>
    public bool TrafficLights { get; set; }

    /// <summary>
    /// True when the background is light (Silver, macOS Light): the Settings window then
    /// uses its light palette, so one theme drives every IslandX window.
    /// </summary>
    public bool IsLight()
    {
        string hex = Values.Valid(BackgroundColor, new IslandTheme().BackgroundColor)[1..];
        int rgb = Convert.ToInt32(hex[^6..], 16);
        double luminance = (0.2126 * (rgb >> 16 & 0xFF) + 0.7152 * (rgb >> 8 & 0xFF) + 0.0722 * (rgb & 0xFF)) / 255;
        return luminance > 0.5;
    }

    /// <summary>Transparent room the window needs around the pill for the shadow, glow and spring overshoot.</summary>
    public double EffectMargin()
    {
        double shadow = ShadowEnabled ? ShadowBlur * 1.25 : 0;
        double glow = GlowEnabled ? GlowSize * 1.5 : 0;
        return Math.Max(16, Math.Max(shadow, glow)) + 8;
    }

    /// <summary>Clamps every value into range; invalid colors get their defaults. Returns this instance.</summary>
    public IslandTheme Normalize()
    {
        var d = new IslandTheme();
        Name = string.IsNullOrWhiteSpace(Name) ? CustomName : Name.Trim()[..Math.Min(Name.Trim().Length, 60)];

        CompactWidth = Math.Clamp(CompactWidth, 60, 600);
        CompactHeight = Math.Clamp(CompactHeight, 20, 80);
        ExpandedWidth = Math.Clamp(ExpandedWidth, 280, 900);
        ExpandedHeight = Math.Clamp(ExpandedHeight, 100, 600);
        CompactCornerRadius = Math.Clamp(CompactCornerRadius, 0, 100);
        ExpandedCornerRadius = Math.Clamp(ExpandedCornerRadius, 0, 300);
        Padding = Math.Clamp(Padding, 8, 80);

        BackgroundColor = Values.Valid(BackgroundColor, d.BackgroundColor);
        GradientColor = Values.Valid(GradientColor, d.GradientColor);
        GradientAngle = ((GradientAngle % 360) + 360) % 360;
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 10, 100);
        TextColor = Values.Valid(TextColor, d.TextColor);
        SecondaryTextColor = Values.Valid(SecondaryTextColor, d.SecondaryTextColor);
        AccentColor = Values.Valid(AccentColor, d.AccentColor);
        BorderColor = Values.Valid(BorderColor, d.BorderColor);
        BorderThickness = Values.Finite(BorderThickness, d.BorderThickness, 0, 6);
        if (BorderEnabled && BorderThickness <= 0)
        {
            BorderThickness = 1; // Turned on with no width: show the default outline.
        }

        ShadowOpacity = Math.Clamp(ShadowOpacity, 0, 100);
        ShadowBlur = Math.Clamp(ShadowBlur, 0, 40);
        GlowColor = Values.Valid(GlowColor, d.GlowColor);
        GlowSize = Math.Clamp(GlowSize, 2, 40);
        GlassSheen = Math.Clamp(GlassSheen, 0, 100);
        GlossLight = Math.Clamp(GlossLight, 0, 100);

        FontFamily = string.IsNullOrWhiteSpace(FontFamily) || FontFamily.Length > 100 ? d.FontFamily : FontFamily.Trim();
        FontScale = Values.Finite(FontScale, d.FontScale, 0.7, 1.6);
        return this;
    }
}
