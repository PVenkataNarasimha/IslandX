using System.Text.Json;
using System.Text.Json.Serialization;

namespace IslandX.Core;

/// <summary>JSON format shared by settings and theme files.</summary>
public static class IslandJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>A deep copy, so edits to one never leak into the other.</summary>
    public static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;

    /// <summary>Writes atomically: a crash mid-write never leaves a half-written file.</summary>
    public static void WriteFile<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>Result of reading settings.json.</summary>
/// <param name="Settings">Always usable: defaults for anything missing or invalid.</param>
/// <param name="FileExists">False on first run.</param>
/// <param name="Error">Set when the file exists but can't be read; the file is left as it is.</param>
public sealed record SettingsLoadResult(IslandSettings Settings, bool FileExists, string? Error);

/// <summary>Reads and writes settings as JSON in a local file. Nothing leaves the machine.</summary>
public sealed class SettingsStore(string filePath)
{
    public string FilePath { get; } = filePath;

    /// <summary>%LOCALAPPDATA%\IslandX, shared with the C++ version (which uses settings.ini).</summary>
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslandX");

    public SettingsLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            return new(new IslandSettings(), false, null);
        }
        try
        {
            string json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<IslandSettings>(json, IslandJson.Options) ?? new IslandSettings();
            return new(settings.Normalize(), true, null);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Don't overwrite a file the user is editing: report it and use defaults.
            return new(new IslandSettings(), true, e.Message);
        }
    }

    public void Save(IslandSettings settings) => IslandJson.WriteFile(FilePath, settings);
}
