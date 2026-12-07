namespace IslandX.Core;

public enum WeatherKind { Clear, PartlyCloudy, Cloudy, Fog, Rain, Snow, Storm }

/// <summary>Current weather as shown on the island.</summary>
public sealed record WeatherNow(double Temperature, bool Fahrenheit, int Code, bool IsDay, string Place, DateTimeOffset Updated)
{
    public string Description => WeatherCodes.Describe(Code);
    public WeatherKind Kind => WeatherCodes.Kind(Code);
}

/// <summary>WMO weather codes, as Open-Meteo reports them.</summary>
public static class WeatherCodes
{
    public static WeatherKind Kind(int code) => code switch
    {
        0 or 1 => WeatherKind.Clear,
        2 => WeatherKind.PartlyCloudy,
        3 => WeatherKind.Cloudy,
        45 or 48 => WeatherKind.Fog,
        >= 51 and <= 67 or >= 80 and <= 82 => WeatherKind.Rain,
        >= 71 and <= 77 or 85 or 86 => WeatherKind.Snow,
        >= 95 and <= 99 => WeatherKind.Storm,
        _ => WeatherKind.Cloudy,
    };

    public static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle",
        >= 61 and <= 67 => "Rain",
        >= 71 and <= 77 => "Snow",
        >= 80 and <= 82 => "Showers",
        85 or 86 => "Snow showers",
        >= 95 and <= 99 => "Thunderstorm",
        _ => "Unknown",
    };
}
