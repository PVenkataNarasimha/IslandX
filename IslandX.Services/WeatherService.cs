using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using IslandX.Core;

namespace IslandX.Services;

/// <summary>
/// Current weather from Open-Meteo (open data, no account or key). Only the
/// city name, then its coordinates, are sent. Called only when the user
/// turned weather on, and at most every 30 minutes, when the dashboard opens.
/// </summary>
public sealed class WeatherService : IDisposable
{
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    string? _city;
    (double Lat, double Lon, string Place)? _location;

    public async Task<WeatherNow> GetAsync(string city, CancellationToken cancel = default)
    {
        if (_city != city || _location is null)
        {
            _location = await FindAsync(city, cancel);
            _city = city;
        }
        var (lat, lon, place) = _location.Value;
        bool fahrenheit = !RegionInfo.CurrentRegion.IsMetric;
        string url = string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code,is_day{(fahrenheit ? "&temperature_unit=fahrenheit" : "")}");
        using var doc = JsonDocument.Parse(await _http.GetStringAsync(url, cancel));
        var current = doc.RootElement.GetProperty("current");
        return new WeatherNow(
            current.GetProperty("temperature_2m").GetDouble(),
            fahrenheit,
            current.GetProperty("weather_code").GetInt32(),
            current.GetProperty("is_day").GetInt32() == 1,
            place,
            DateTimeOffset.Now);
    }

    async Task<(double, double, string)> FindAsync(string city, CancellationToken cancel)
    {
        string url = $"https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&name={Uri.EscapeDataString(city)}";
        using var doc = JsonDocument.Parse(await _http.GetStringAsync(url, cancel));
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"No place called \"{city}\" was found.");
        }
        var r = results[0];
        return (r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), r.GetProperty("name").GetString() ?? city);
    }

    public void Dispose() => _http.Dispose();
}
