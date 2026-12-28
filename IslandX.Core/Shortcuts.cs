namespace IslandX.Core;

/// <summary>Something a keyboard shortcut can do. <see cref="Id"/> is what settings.json stores.</summary>
public sealed record ShortcutAction(string Id, string Name, string Group);

/// <summary>
/// The actions a keyboard shortcut can run, beyond the three original ones (open or close,
/// hide or show, quick note), which keep their own settings. New actions have no keys
/// until the user picks some, so IslandX never takes a shortcut another app uses.
/// </summary>
public static class Shortcuts
{
    public const string PagePrefix = "page.";

    public static readonly IReadOnlyList<ShortcutAction> All =
    [
        new("page.home", "Home", "Open a page"),
        new("page.music", "Music", "Open a page"),
        new("page.focus", "Focus", "Open a page"),
        new("page.screentime", "Screen time", "Open a page"),
        new("page.clipboard", "Clipboard", "Open a page"),
        new("page.notes", "Notes", "Open a page"),
        new("page.calendar", "Calendar", "Open a page"),
        new("page.notifications", "Notifications", "Open a page"),
        new("page.controls", "Controls", "Open a page"),
        new("page.system", "System", "Open a page"),
        new("page.weather", "Weather", "Open a page"),
        new("page.units", "Units", "Open a page"),
        new("page.search", "Search", "Open a page"),
        new("media.playpause", "Play or pause", "Music"),
        new("media.next", "Next track", "Music"),
        new("media.previous", "Previous track", "Music"),
        new("focus.toggle", "Start or pause the focus timer", "Focus and health"),
        new("water.add", "Add a glass of water", "Focus and health"),
        new("mic.mute", "Mute or unmute the microphone", "Devices"),
        new("message.flash", "Show your message", "Island"),
        new("phone.pair", "Pair a phone", "Island"),
    ];

    public static ShortcutAction? Find(string id) => All.FirstOrDefault(a => a.Id == id);

    /// <summary>Known actions with a valid shortcut, in canonical form ("Ctrl+Alt+M"); unknown ids and blanks dropped.</summary>
    public static Dictionary<string, string> Clean(Dictionary<string, string>? shortcuts)
    {
        var clean = new Dictionary<string, string>();
        foreach (var (id, text) in shortcuts ?? [])
        {
            if (Find(id) is not null && Hotkey.TryParse(text, out var hotkey))
            {
                clean[id] = hotkey.ToString();
            }
        }
        return clean;
    }

    /// <summary>
    /// The shortcuts given to more than one action, each with the names of its actions
    /// ("Ctrl+Alt+M" -> Music, Mute or unmute the microphone). Windows lets only one of them work.
    /// </summary>
    public static IReadOnlyList<(string Hotkey, IReadOnlyList<string> Actions)> Conflicts(IEnumerable<(string Name, string Hotkey)> assigned) =>
        [.. assigned
            .Where(a => Hotkey.TryParse(a.Hotkey, out _))
            .GroupBy(a => Hotkey.TryParse(a.Hotkey, out var h) ? h.ToString() : "")
            .Where(g => g.Count() > 1)
            .Select(g => (g.Key, (IReadOnlyList<string>)[.. g.Select(a => a.Name)]))];
}
