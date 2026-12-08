namespace IslandX.Core;

public enum WeatherKind { Clear, PartlyCloudy, Cloudy, Fog, Rain, Snow, Storm }

/// <summary>Current weather as shown on the island.</summary>
public sealed record WeatherNow(double Temperature, bool Fahrenheit, int Code, bool IsDay, string Place, DateTimeOffset Updated, WeatherDetails? Details = null)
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

public enum TemperatureUnit { Auto, Celsius, Fahrenheit }

public sealed record WeatherHour(DateTime Time, double Temperature, int Code);

public sealed record WeatherDay(DateOnly Date, double Min, double Max, int Code);

/// <summary>The weather page: today's details, the next hours and five days.</summary>
public sealed record WeatherDetails(
    double Humidity, double Wind, string WindUnit, double UvMax,
    DateTime? Sunrise, DateTime? Sunset,
    IReadOnlyList<WeatherHour> Hours, IReadOnlyList<WeatherDay> Days);

/// <summary>Reads an Open-Meteo forecast answer. Pure, so it is tested without the network.</summary>
public static class WeatherForecast
{
    /// <summary>The query part of the forecast URL (after the coordinates).</summary>
    public static string Query(bool fahrenheit) =>
        "&current=temperature_2m,weather_code,is_day,relative_humidity_2m,wind_speed_10m"
        + "&hourly=temperature_2m,weather_code"
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,uv_index_max"
        + "&forecast_days=5&timezone=auto"
        + (fahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "");

    public static bool UseFahrenheit(TemperatureUnit unit, bool regionIsMetric) =>
        unit == TemperatureUnit.Fahrenheit || (unit == TemperatureUnit.Auto && !regionIsMetric);

    /// <summary>Current weather plus details. Missing parts leave details empty instead of failing.</summary>
    public static WeatherNow Parse(System.Text.Json.JsonElement root, bool fahrenheit, string place, DateTimeOffset now)
    {
        var current = root.GetProperty("current");
        var weather = new WeatherNow(
            current.GetProperty("temperature_2m").GetDouble(),
            fahrenheit,
            current.GetProperty("weather_code").GetInt32(),
            current.GetProperty("is_day").GetInt32() == 1,
            place,
            now);
        double Num(System.Text.Json.JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : double.NaN;

        var hours = new List<WeatherHour>();
        DateTime localNow = current.TryGetProperty("time", out var ct) && DateTime.TryParse(ct.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t0) ? t0 : now.LocalDateTime;
        if (root.TryGetProperty("hourly", out var hourly) && hourly.TryGetProperty("time", out var ht))
        {
            var temps = hourly.GetProperty("temperature_2m");
            var codes = hourly.GetProperty("weather_code");
            for (int i = 0; i < ht.GetArrayLength() && hours.Count < 12; i++)
            {
                if (DateTime.TryParse(ht[i].GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time)
                    && time >= localNow.AddMinutes(-59) && temps[i].ValueKind == System.Text.Json.JsonValueKind.Number)
                {
                    hours.Add(new WeatherHour(time, temps[i].GetDouble(), codes[i].ValueKind == System.Text.Json.JsonValueKind.Number ? codes[i].GetInt32() : 3));
                }
            }
        }
        var days = new List<WeatherDay>();
        DateTime? sunrise = null, sunset = null;
        double uv = double.NaN;
        if (root.TryGetProperty("daily", out var daily) && daily.TryGetProperty("time", out var dt))
        {
            for (int i = 0; i < dt.GetArrayLength() && days.Count < 5; i++)
            {
                if (DateOnly.TryParse(dt[i].GetString(), System.Globalization.CultureInfo.InvariantCulture, out var date))
                {
                    days.Add(new WeatherDay(date, daily.GetProperty("temperature_2m_min")[i].GetDouble(), daily.GetProperty("temperature_2m_max")[i].GetDouble(),
                        daily.GetProperty("weather_code")[i].GetInt32()));
                }
            }
            DateTime? At(string name) => daily.TryGetProperty(name, out var a) && a.GetArrayLength() > 0
                && DateTime.TryParse(a[0].GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var v) ? v : null;
            sunrise = At("sunrise");
            sunset = At("sunset");
            if (daily.TryGetProperty("uv_index_max", out var uvs) && uvs.GetArrayLength() > 0 && uvs[0].ValueKind == System.Text.Json.JsonValueKind.Number)
            {
                uv = uvs[0].GetDouble();
            }
        }
        return weather with
        {
            Details = new WeatherDetails(Num(current, "relative_humidity_2m"), Num(current, "wind_speed_10m"), fahrenheit ? "mph" : "km/h", uv, sunrise, sunset, hours, days),
        };
    }

    /// <summary>"Low", "Moderate", "High", "Very high" or "Extreme" (WHO UV index bands).</summary>
    public static string UvBand(double uv) => uv switch
    {
        double.NaN => "",
        < 3 => "Low",
        < 6 => "Moderate",
        < 8 => "High",
        < 11 => "Very high",
        _ => "Extreme",
    };
}
