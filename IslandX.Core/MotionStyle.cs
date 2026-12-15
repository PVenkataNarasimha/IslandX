namespace IslandX.Core;

/// <summary>How the island moves, as one choice in Settings. Each is a set of speed, bounce and zoom.</summary>
public enum MotionStyle { Calm, Smooth, Bouncy }

public static class MotionStyles
{
    /// <summary>
    /// Bouncy stops at 70: opening the dashboard then overshoots by about 22 DIPs, which still fits in
    /// the window's margin (<see cref="IslandTheme.EffectMargin"/>); more would be cut off.
    /// </summary>
    static readonly (MotionStyle Style, double Speed, int Bounce, int Intensity)[] All =
    [
        (MotionStyle.Calm, 0.75, 0, 25),
        (MotionStyle.Smooth, 1.0, 45, 50), // The defaults.
        (MotionStyle.Bouncy, 1.0, 70, 80),
    ];

    /// <summary>The style these settings add up to; null when they were set by hand in settings.json.</summary>
    public static MotionStyle? Of(IslandSettings s)
    {
        foreach (var m in All)
        {
            if (m.Speed == s.AnimationSpeed && m.Bounce == s.Bounce && m.Intensity == s.AnimationIntensity)
            {
                return m.Style;
            }
        }
        return null;
    }

    public static void Apply(IslandSettings s, MotionStyle style)
    {
        var m = All.First(a => a.Style == style);
        (s.AnimationSpeed, s.Bounce, s.AnimationIntensity) = (m.Speed, m.Bounce, m.Intensity);
    }
}
