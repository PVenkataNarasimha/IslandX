namespace IslandX.Core;

/// <summary>A widget that can sit on the dashboard's Home grid.</summary>
public sealed record HomeWidget(string Id, string Name, string Description, string Glyph);

/// <summary>The Home grid's widgets (3 x 2 slots) and the dock's hideable pages. Pure and tested.</summary>
public static class HomeWidgets
{
    public const int Slots = 6;

    public static readonly IReadOnlyList<HomeWidget> All =
    [
        new("screen", "Screen time", "Today's time in front of the screen", ""),
        new("system", "System", "CPU, memory and disk", ""),
        new("weather", "Weather", "Your town, now", ""),
        new("music", "Now playing", "What's playing, with play and pause", ""),
        new("focus", "Focus", "Your timer, with start and pause", ""),
        new("clipboard", "Clipboard", "Your latest copies", ""),
        new("notes", "Notes", "Your latest note", ""),
        new("clock", "Clock", "The time and date, large", ""),
        new("water", "Water", "Glasses today", ""),
        new("message", "Message", "Flash your own line on the island", ""),
    ];

    public static readonly IReadOnlyList<string> Default = ["screen", "weather", "notes", "clipboard", "focus", "system"];

    public static HomeWidget? Find(string id) => All.FirstOrDefault(w => w.Id == id);

    /// <summary>Known ids only, no duplicates, at most <see cref="Slots"/>. Null means the default set.</summary>
    public static List<string>? Clean(IEnumerable<string?>? ids) =>
        ids is null ? null : ids.Where(id => id is not null && Find(id) is not null).Select(id => id!).Distinct().Take(Slots).ToList();

    /// <summary>The widgets not on Home yet whose name or description matches <paramref name="query"/>.</summary>
    public static IEnumerable<HomeWidget> Available(IReadOnlyCollection<string> onHome, string? query)
    {
        string q = (query ?? "").Trim();
        return All.Where(w => !onHome.Contains(w.Id)
                              && (q.Length == 0 || w.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || w.Description.Contains(q, StringComparison.OrdinalIgnoreCase)));
    }
}
