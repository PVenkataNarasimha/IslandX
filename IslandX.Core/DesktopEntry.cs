namespace IslandX.Core;

/// <summary>The .desktop files that tell Linux desktops which apps there are.</summary>
public static class DesktopEntry
{
    /// <summary>The app's name in the user's language; null for a file that is no app, or one this desktop's app list leaves out.</summary>
    /// <param name="language">"de" or "pt_BR"</param>
    /// <param name="desktops">XDG_CURRENT_DESKTOP: "ubuntu:GNOME"</param>
    public static string? AppName(IEnumerable<string> lines, string language, string desktops)
    {
        var values = new Dictionary<string, string>();
        bool inside = false;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                if (inside)
                {
                    break; // The groups after it are the app's own actions, with names of their own.
                }
                inside = line == "[Desktop Entry]";
            }
            else if (inside && !line.StartsWith('#') && line.IndexOf('=') is > 0 and var at)
            {
                values.TryAdd(line[..at].TrimEnd(), line[(at + 1)..].TrimStart());
            }
        }
        var here = desktops.Split(':', StringSplitOptions.RemoveEmptyEntries);
        bool Names(string key) => values.TryGetValue(key, out var list) && list.Split(';').Intersect(here, StringComparer.OrdinalIgnoreCase).Any();
        if (values.GetValueOrDefault("Type") != "Application" || values.GetValueOrDefault("NoDisplay") == "true" || values.GetValueOrDefault("Hidden") == "true"
            || (values.ContainsKey("OnlyShowIn") && !Names("OnlyShowIn")) || Names("NotShowIn"))
        {
            return null;
        }
        string? name = values.GetValueOrDefault($"Name[{language}]") ?? values.GetValueOrDefault($"Name[{language.Split('_')[0]}]") ?? values.GetValueOrDefault("Name");
        return name is { Length: > 0 } ? name : null;
    }
}
