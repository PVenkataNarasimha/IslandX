namespace IslandX.Core;

public sealed record Unit(string Name, string Symbol, double ToBase);

public sealed record UnitCategory(string Name, IReadOnlyList<Unit> Units);

/// <summary>Offline unit conversion. Factors are exact definitions (SI, international yard and pound, US liquid gallon).</summary>
public static class Units
{
    public static readonly IReadOnlyList<UnitCategory> All =
    [
        new("Length", [new("Millimetre", "mm", 0.001), new("Centimetre", "cm", 0.01), new("Metre", "m", 1), new("Kilometre", "km", 1000),
            new("Inch", "in", 0.0254), new("Foot", "ft", 0.3048), new("Yard", "yd", 0.9144), new("Mile", "mi", 1609.344)]),
        new("Mass", [new("Gram", "g", 0.001), new("Kilogram", "kg", 1), new("Tonne", "t", 1000), new("Ounce", "oz", 0.028349523125),
            new("Pound", "lb", 0.45359237), new("Stone", "st", 6.35029318)]),
        new("Temperature", [new("Celsius", "°C", 1), new("Fahrenheit", "°F", 1), new("Kelvin", "K", 1)]),
        new("Data", [new("Byte", "B", 1), new("Kilobyte", "KB", 1e3), new("Megabyte", "MB", 1e6), new("Gigabyte", "GB", 1e9), new("Terabyte", "TB", 1e12),
            new("Kibibyte", "KiB", 1024), new("Mebibyte", "MiB", 1048576), new("Gibibyte", "GiB", 1073741824), new("Bit", "bit", 0.125)]),
        new("Volume", [new("Millilitre", "mL", 0.001), new("Litre", "L", 1), new("Cubic metre", "m³", 1000), new("Teaspoon (US)", "tsp", 0.00492892159375),
            new("Tablespoon (US)", "tbsp", 0.01478676478125), new("Cup (US)", "cup", 0.2365882365), new("Fluid ounce (US)", "fl oz", 0.0295735295625),
            new("Gallon (US)", "gal", 3.785411784)]),
        new("Speed", [new("Metres per second", "m/s", 1), new("Kilometres per hour", "km/h", 1 / 3.6), new("Miles per hour", "mph", 0.44704),
            new("Knot", "kn", 1852.0 / 3600)]),
        new("Time", [new("Second", "s", 1), new("Minute", "min", 60), new("Hour", "h", 3600), new("Day", "d", 86400), new("Week", "wk", 604800),
            new("Millisecond", "ms", 0.001)]),
    ];

    public static UnitCategory? Category(string name) => All.FirstOrDefault(c => c.Name == name);

    public static double Convert(double value, Unit from, Unit to, string category)
    {
        if (category != "Temperature")
        {
            return value * from.ToBase / to.ToBase;
        }
        double kelvin = from.Symbol switch { "°F" => (value - 32) * 5 / 9 + 273.15, "K" => value, _ => value + 273.15 };
        return to.Symbol switch { "°F" => (kelvin - 273.15) * 9 / 5 + 32, "K" => kelvin, _ => kelvin - 273.15 };
    }

    /// <summary>Up to 6 significant digits, no trailing zeros: "1.60934", "1e+09" only past a billion.</summary>
    public static string Format(double v)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if (!double.IsFinite(v))
        {
            return "–";
        }
        double a = Math.Abs(v);
        if (a != 0 && (a >= 1e9 || a < 1e-4))
        {
            return v.ToString("0.#####e+0", culture);
        }
        int decimals = a == 0 ? 0 : Math.Clamp(6 - ((int)Math.Floor(Math.Log10(a)) + 1), 0, 10);
        return Math.Round(v, decimals).ToString("0.##########", culture);
    }
}
