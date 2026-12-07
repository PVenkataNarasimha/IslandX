namespace IslandX.Core;

/// <summary>The built-in themes. Each call returns a new, independent copy.</summary>
public static class ThemePresets
{
    /// <summary>The default theme's name.</summary>
    public const string DefaultName = "Midnight Black";

    public static IReadOnlyList<IslandTheme> All() =>
    [
        Default(),
        new IslandTheme
        {
            // Frosted: a translucent tint, a lighter top edge and a fine white rim. The island
            // can't blur what is behind it (see the Appearance page), so the glass is tint only.
            Name = "Liquid Glass",
            GlassSheen = 70,
            ExpandedCornerRadius = 32,
            BackgroundColor = "#FF2A3140", GradientEnabled = true, GradientColor = "#FF151922", GradientAngle = 90,
            BackgroundOpacity = 72,
            TextColor = "#FFFFFFFF", SecondaryTextColor = "#C8FFFFFF", AccentColor = "#FF8AB4FF",
            BorderColor = "#38FFFFFF", BorderThickness = 1,
            ShadowEnabled = true, ShadowOpacity = 32, ShadowBlur = 22,
        },
        new IslandTheme
        {
            Name = "Aurora",
            GlassSheen = 30,
            BackgroundColor = "#FF0B1020", GradientEnabled = true, GradientColor = "#FF1D1038", GradientAngle = 35,
            TextColor = "#FFFFFFFF", SecondaryTextColor = "#B3D9E2FF", AccentColor = "#FF5EF0C8",
            BorderColor = "#407A5CFF", BorderThickness = 1,
            ShadowEnabled = false,
            GlowEnabled = true, GlowColor = "#FF7A5CFF", GlowSize = 12,
        },
        new IslandTheme
        {
            Name = "Minimal Dark",
            CompactWidth = 120, CompactHeight = 32,
            ExpandedWidth = 380, ExpandedHeight = 130, ExpandedCornerRadius = 26,
            Padding = 26,
            BackgroundColor = "#FF161618", GradientEnabled = false,
            TextColor = "#FFF2F2F2", SecondaryTextColor = "#8CFFFFFF", AccentColor = "#FFE6E6E6",
            BorderColor = "#14FFFFFF", BorderThickness = 1,
            ShadowEnabled = true, ShadowOpacity = 25, ShadowBlur = 14,
        },
        new IslandTheme
        {
            Name = "Pure Black",
            CompactWidth = 110, CompactHeight = 30,
            ExpandedWidth = 360, ExpandedHeight = 120, ExpandedCornerRadius = 60,
            Padding = 30,
            BackgroundColor = "#FF000000", GradientEnabled = false,
            TextColor = "#FFFFFFFF", SecondaryTextColor = "#80FFFFFF", AccentColor = "#FF0A84FF",
            BorderThickness = 0, ShadowEnabled = false,
        },
        new IslandTheme
        {
            Name = "Windows Fluent",
            GlassSheen = 15,
            CompactWidth = 140, CompactHeight = 36, CompactCornerRadius = 8,
            ExpandedWidth = 420, ExpandedHeight = 150, ExpandedCornerRadius = 8,
            Padding = 24,
            BackgroundColor = "#FF2B2B2B", GradientEnabled = true, GradientColor = "#FF202020", GradientAngle = 90,
            BackgroundOpacity = 96,
            TextColor = "#FFFFFFFF", SecondaryTextColor = "#C5FFFFFF", AccentColor = "#FF4CC2FF",
            BorderColor = "#24FFFFFF", BorderThickness = 1,
            ShadowEnabled = true, ShadowOpacity = 45, ShadowBlur = 20,
            FontFamily = "Segoe UI Variable Text",
        },
    ];

    /// <summary>The default theme: an almost black pill with a fine rim and an electric blue-violet accent.</summary>
    public static IslandTheme Default() => new() { Name = DefaultName, GlassSheen = 25 }; // Otherwise IslandTheme's own defaults.
}
