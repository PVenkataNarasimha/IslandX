namespace IslandX.Core;

/// <summary>
/// Apps on Ubuntu, as GNOME names them: a desktop id ("firefox_firefox.desktop", "org.gnome.Nautilus.desktop",
/// "com.discordapp.Discord.desktop") rather than Windows' program file ("discord.exe"). On a Mac, by their names
/// ("Google Chrome").
/// </summary>
public static class LinuxApps
{
    static readonly HashSet<string> Browsers = new(StringComparer.Ordinal)
    {
        "firefox", "chrome", "chromium", "brave", "edge", "vivaldi", "opera", "librewolf", "zen", "floorp", "epiphany", "waterfox", "thorium", "yandex", "whale",
        "safari", "arc", "orion", "duckduckgo",
    };

    /// <summary>
    /// The key screen time keeps an app under: its desktop id, lower case, without ".desktop"; a snap's
    /// "firefox_firefox" is "firefox". Empty for none.
    /// </summary>
    public static string Key(string? desktopId)
    {
        string id = (desktopId ?? "").Trim().ToLowerInvariant();
        if (id.EndsWith(".desktop", StringComparison.Ordinal))
        {
            id = id[..^".desktop".Length];
        }
        int snap = id.IndexOf('_');
        return snap > 0 ? id[..snap] : id;
    }

    /// <summary>
    /// True when an app in the list (typed in Settings, or kept from Windows as "discord.exe") is this one:
    /// the same key, or one of the key's words ("discord" is com.discordapp.discord, "chrome" is google-chrome).
    /// </summary>
    public static bool Matches(string key, IEnumerable<string> apps)
    {
        if (key.Length == 0)
        {
            return false;
        }
        var words = Words(key);
        foreach (string app in apps)
        {
            string name = Key(app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app);
            if (name.Length > 0 && (name == key || words.Contains(name)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The keys of today's apps that are in the list, for the daily limit.</summary>
    public static IEnumerable<string> InList(IEnumerable<string> keys, IEnumerable<string> apps) => keys.Where(k => Matches(k, apps));

    public static bool IsBrowser(string key) => Words(key).Overlaps(Browsers);

    static HashSet<string> Words(string key) => [.. key.Split(['.', '-', '_', ' '], StringSplitOptions.RemoveEmptyEntries)];
}
