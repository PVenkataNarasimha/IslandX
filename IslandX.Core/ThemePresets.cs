namespace IslandX.Core;

/// <summary>
/// The built-in themes: the only looks Settings offers since 0.17.1 (no hand-tuned sizes or
/// effects). All share one size and shape, so switching theme never moves anything.
/// Each call returns a new, independent copy.
/// </summary>
public static class ThemePresets
{
    /// <summary>The default theme's name.</summary>
    public const string DefaultName = "Midnight";

    public static IReadOnlyList<IslandTheme> All() =>
    [
        Default(),
        Make("Pure Black", "#FF000000", "#FF000000", "#FFFFFFFF", "#8CFFFFFF", "#FF0A84FF", sheen: 0),
        Make("Ember", "#FF1E120C", "#FF120A07", "#FFFFF4EC", "#B3FFD9C2", "#FFFFB27A", sheen: 22),
        Make("Vivid", "#FF1D2A4A", "#FF111A30", "#FFFFFFFF", "#BFD6E4FF", "#FF9FC3FF", sheen: 30),
        // Graphite: charcoal with a quiet grey accent, for people who want no colour at all.
        Make("Graphite", "#FF2C2D31", "#FF1B1C1F", "#FFF2F2F4", "#A6E6E6EA", "#FF9A9AA1", sheen: 20),
        Make("Silver", "#FFEDEFF4", "#FFDDE1E9", "#FF16181D", "#9916181D", "#FF2F6FEB", sheen: 0),
        // See-through: a translucent tint with a bright top shine. The island can't blur what is
        // behind it (software rendering), so the glass is tint and sheen only.
        LiquidGlass(),
        // Glossy: deep violet with a strong shine and a soft glow around the edge.
        Glow(Make("Aurora", "#FF0B1020", "#FF1D1038", "#FFFFFFFF", "#B3D9E2FF", "#FF5EF0C8", sheen: 55), "#FF7A5CFF"),
        Glossy(),
        MacDark(),
        MacLight(),
    ];

    /// <summary>
    /// macOS dark mode: a black island like the MacBook notch, system blue, and traffic-light
    /// window buttons. The font is SF Pro when it is installed (Apple's font, not shipped with
    /// IslandX), else Segoe UI Variable.
    /// </summary>
    static IslandTheme MacDark()
    {
        var t = Make("macOS Dark", "#FF000000", "#FF000000", "#FFFFFFFF", "#99EBEBF5", "#FF0A84FF", sheen: 0);
        return Mac(t);
    }

    /// <summary>macOS light mode: a frosted light island like Control Center, with dark text.</summary>
    static IslandTheme MacLight()
    {
        var t = Make("macOS Light", "#FFF6F6F8", "#FFE8E8ED", "#FF1D1D1F", "#99000000", "#FF007AFF", sheen: 40);
        t.BackgroundOpacity = 94;
        t.ShadowOpacity = 22;
        t.ShadowBlur = 24;
        return Mac(t);
    }

    static IslandTheme Mac(IslandTheme t)
    {
        t.TrafficLights = true;
        t.FontFamily = MacFont;
        return t;
    }

    /// <summary>SF Pro first when installed; WPF falls back to the next family in the list.</summary>
    public const string MacFont = "SF Pro Display, Segoe UI Variable Display";

    /// <summary>
    /// Apple-style gloss, after the glass in Loop: a near-black body lit diagonally, teal light
    /// glowing in from the top-left corner and a bright hairline rim. Unlike Liquid Glass (a clear,
    /// colourless tint) it is solid and coloured: the light, not see-through, makes the gloss.
    /// </summary>
    static IslandTheme Glossy()
    {
        var t = Make("Glossy", "#FF262B36", "#FF0B0D12", "#FFF5F6FA", "#FFB3B8C6", "#FF4FC3B0", sheen: 35);
        t.GradientAngle = 45; // Top-left to bottom-right, like Loop's glass.
        t.GlossLight = 100;
        t.ShadowOpacity = 45;
        t.ShadowBlur = 24;
        return t;
    }

    static IslandTheme LiquidGlass()
    {
        var t = Make("Liquid Glass", "#FF2A3140", "#FF151922", "#FFFFFFFF", "#C8FFFFFF", "#FF8AB4FF", sheen: 70);
        t.BackgroundOpacity = 72;
        t.ShadowOpacity = 32;
        t.ShadowBlur = 22;
        return t;
    }

    static IslandTheme Glow(IslandTheme t, string color)
    {
        t.GlowEnabled = true;
        t.GlowColor = color;
        t.GlowSize = 12;
        return t;
    }

    /// <summary>The theme with this name (case ignored; the old default "Midnight Black" is Midnight), or null.</summary>
    public static IslandTheme? Find(string? name)
    {
        string? n = string.Equals(name?.Trim(), "Midnight Black", StringComparison.OrdinalIgnoreCase) ? DefaultName : name?.Trim();
        return All().FirstOrDefault(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The theme to switch to when the theme follows the system and the system is now light or dark;
    /// null when nothing should change (not following, or the right theme is already on).
    /// </summary>
    public static IslandTheme? ForMode(IslandSettings s, bool systemLight)
    {
        if (!s.ThemeFollowsSystem)
        {
            return null;
        }
        var want = Find(systemLight ? s.LightTheme : s.DarkTheme);
        return want is null || string.Equals(want.Name, s.Theme?.Name, StringComparison.OrdinalIgnoreCase) ? null : want;
    }

    /// <summary>
    /// A theme picked by hand while the theme follows the system becomes the theme for the mode the
    /// system is in now, so the next switch doesn't undo the pick.
    /// </summary>
    public static void Picked(IslandSettings s, string name, bool systemLight)
    {
        if (s.ThemeFollowsSystem && Find(name) is { } t)
        {
            if (systemLight) s.LightTheme = t.Name; else s.DarkTheme = t.Name;
        }
    }

    /// <summary>The default theme: deep navy glass with a soft blue accent.</summary>
    public static IslandTheme Default() =>
        Make(DefaultName, "#FF141826", "#FF0A0C12", "#FFF4F5F8", "#B3C9CEDB", "#FF6EA8FF", sheen: 25);

    static IslandTheme Make(string name, string back, string gradient, string text, string secondary, string accent, int sheen) => new()
    {
        Name = name,
        BackgroundColor = back,
        GradientEnabled = back != gradient,
        GradientColor = gradient,
        GradientAngle = 90,
        TextColor = text,
        SecondaryTextColor = secondary,
        AccentColor = accent,
        GlassSheen = sheen,
        ExpandedCornerRadius = 34,
    };
}
