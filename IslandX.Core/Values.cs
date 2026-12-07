using System.Text.RegularExpressions;

namespace IslandX.Core;

/// <summary>Validation helpers for user-editable values.</summary>
public static partial class Values
{
    /// <summary>#RRGGBB or #AARRGGBB.</summary>
    public static bool IsValid(string? text) => text is not null && Pattern().IsMatch(text);

    public static string Valid(string? text, string fallback) => IsValid(text) ? text! : fallback;

    public static double Finite(double v, double fallback, double lo, double hi) =>
        double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex Pattern();
}
