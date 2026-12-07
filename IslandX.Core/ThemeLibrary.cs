using System.Text.Json;

namespace IslandX.Core;

/// <summary>The user's saved themes: one JSON file each in a local folder.</summary>
public sealed class ThemeLibrary(string directory)
{
    /// <summary>Real theme files are about 1 KB; anything far bigger isn't one.</summary>
    const long MaxFileBytes = 64 * 1024;

    public string Directory { get; } = directory;

    /// <summary>Saved themes by name. Unreadable files are skipped, not deleted.</summary>
    public IReadOnlyList<IslandTheme> LoadAll()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }
        var themes = new List<IslandTheme>();
        foreach (string file in System.IO.Directory.EnumerateFiles(Directory, "*.json"))
        {
            try
            {
                themes.Add(Read(file));
            }
            catch (InvalidDataException)
            {
                // A broken file shouldn't hide the others.
            }
        }
        return themes.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Saves under the theme's name, replacing a saved theme of the same name.</summary>
    public void Save(IslandTheme theme) => IslandJson.WriteFile(PathFor(theme.Name), theme);

    public void Delete(string name)
    {
        string path = PathFor(name);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Reads a theme file from anywhere. Throws InvalidDataException with a readable message.</summary>
    public static IslandTheme Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
            {
                throw new InvalidDataException("The file is too large to be an IslandX theme.");
            }
            var theme = JsonSerializer.Deserialize<IslandTheme>(File.ReadAllText(path), IslandJson.Options)
                        ?? throw new InvalidDataException("The file is empty.");
            return theme.Normalize();
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The file isn't a valid IslandX theme: {e.Message}", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"The file couldn't be read: {e.Message}", e);
        }
    }

    public static void Export(IslandTheme theme, string path) => IslandJson.WriteFile(path, theme);

    string PathFor(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string safe = new(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return Path.Combine(Directory, safe.Trim().TrimEnd('.') + ".json");
    }
}
