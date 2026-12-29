using System.Security.AccessControl;
using System.Security.Principal;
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
    /// <param name="onlyUser">For keys: no other user of the computer can read the file, at any moment.</param>
    public static void WriteFile<T>(string path, T value, bool onlyUser = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        if (onlyUser)
        {
            File.Delete(temp); // One left by a crash would keep its own permissions.
            using var file = CreateForUser(temp);
            JsonSerializer.Serialize(file, value, Options);
        }
        else
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        }
        // A virus scanner or indexer can briefly hold the target open (Windows then says "access denied"); wait it out.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 5 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }

    /// <summary>A new file that only the user can open, from the start; it keeps that when it is moved.</summary>
    static FileStream CreateForUser(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            });
        }
        using var user = WindowsIdentity.GetCurrent();
        var access = new FileSecurity();
        access.SetAccessRuleProtection(isProtected: true, preserveInheritance: false); // Not what its folder allows others.
        access.AddAccessRule(new(user.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, access);
    }
}

/// <summary>Result of reading settings.json.</summary>
/// <param name="Settings">Always usable: defaults for anything missing or invalid.</param>
/// <param name="FileExists">False on first run.</param>
/// <param name="Error">Set when the file exists but can't be read; the file is left as it is.</param>
public sealed record SettingsLoadResult(IslandSettings Settings, bool FileExists, string? Error)
{
    /// <summary>The file was written by an older version and was brought up to date: save it.</summary>
    public bool Migrated { get; init; }
}

/// <summary>Reads and writes settings as JSON in a local file. Nothing leaves the machine.</summary>
public sealed class SettingsStore(string filePath)
{
    public string FilePath { get; } = filePath;

    /// <summary>
    /// %LOCALAPPDATA%\IslandX, shared with the C++ version (which uses settings.ini). The ISLANDX_DATA_DIR
    /// environment variable (an absolute path) replaces it, so a test run (tools/perf/perf-check.ps1)
    /// starts from fresh settings and never touches the user's.
    /// </summary>
    public static string DefaultDirectory { get; } = DataDirectory(Environment.GetEnvironmentVariable("ISLANDX_DATA_DIR"));

    public static string DataDirectory(string? overridePath) =>
        !string.IsNullOrWhiteSpace(overridePath) && Path.IsPathFullyQualified(overridePath)
            ? overridePath
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslandX");

    public SettingsLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            return new(new IslandSettings { SettingsVersion = IslandSettings.CurrentVersion }, false, null);
        }
        try
        {
            string json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<IslandSettings>(json, IslandJson.Options) ?? new IslandSettings();
            int version = settings.SettingsVersion;
            bool migrated = settings.Migrate();
            if (migrated)
            {
                // Keep the file as the older version wrote it, once, before it is saved in the new format.
                string backup = Path.ChangeExtension(FilePath, $".v{version}.bak.json");
                if (!File.Exists(backup))
                {
                    File.Copy(FilePath, backup);
                }
            }
            return new(settings.Normalize(), true, null) { Migrated = migrated };
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Don't overwrite a file the user is editing: report it and use defaults.
            return new(new IslandSettings { SettingsVersion = IslandSettings.CurrentVersion }, true, e.Message);
        }
    }

    public void Save(IslandSettings settings) => IslandJson.WriteFile(FilePath, settings);
}
