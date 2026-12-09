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

    /// <summary>An empty place on Home: widgets can sit in any of the 6 places, not only the first ones.</summary>
    public const string Empty = "";

    /// <summary>
    /// Known ids and <see cref="Empty"/> places only, no duplicates, at most <see cref="Slots"/> places,
    /// no empty places at the end. Unknown ids are dropped (not kept as gaps). Null means the default set.
    /// </summary>
    public static List<string>? Clean(IEnumerable<string?>? ids)
    {
        if (ids is null)
        {
            return null;
        }
        var list = new List<string>();
        var seen = new HashSet<string>();
        foreach (string? id in ids)
        {
            if (list.Count == Slots)
            {
                break;
            }
            if (id == Empty)
            {
                list.Add(Empty);
            }
            else if (id is not null && Find(id) is not null && seen.Add(id))
            {
                list.Add(id);
            }
        }
        return Trim(list);
    }

    /// <summary>How many widgets (not empty places) are on Home.</summary>
    public static int Count(IReadOnlyList<string> places) => places.Count(id => id != Empty);

    /// <summary>The widget at <paramref name="from"/> goes to <paramref name="to"/>; what was there takes its old place.</summary>
    public static List<string> Move(IReadOnlyList<string> places, int from, int to)
    {
        var list = Padded(places);
        if (from is >= 0 and < Slots && to is >= 0 and < Slots)
        {
            (list[from], list[to]) = (list[to], list[from]);
        }
        return Trim(list);
    }

    /// <summary>Puts <paramref name="id"/> at <paramref name="at"/> if that place is empty, else in the first empty place. Unchanged when Home is full.</summary>
    public static List<string> Place(IReadOnlyList<string> places, string id, int at = -1)
    {
        var list = Padded(places);
        if (list.Contains(id))
        {
            return Trim(list);
        }
        int i = at is >= 0 and < Slots && list[at] == Empty ? at : list.IndexOf(Empty);
        if (i >= 0)
        {
            list[i] = id;
        }
        return Trim(list);
    }

    /// <summary>Takes a widget off Home and leaves its place empty, so the others don't move.</summary>
    public static List<string> Remove(IReadOnlyList<string> places, string id)
    {
        var list = places.Select(p => p == id ? Empty : p).ToList();
        return Trim(list);
    }

    static List<string> Padded(IReadOnlyList<string> places)
    {
        var list = places.Take(Slots).ToList();
        while (list.Count < Slots)
        {
            list.Add(Empty);
        }
        return list;
    }

    static List<string> Trim(List<string> list)
    {
        while (list.Count > 0 && list[^1] == Empty)
        {
            list.RemoveAt(list.Count - 1);
        }
        return list;
    }

    /// <summary>The widgets not on Home yet whose name or description matches <paramref name="query"/>.</summary>
    public static IEnumerable<HomeWidget> Available(IReadOnlyCollection<string> onHome, string? query)
    {
        string q = (query ?? "").Trim();
        return All.Where(w => !onHome.Contains(w.Id)
                              && (q.Length == 0 || w.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || w.Description.Contains(q, StringComparison.OrdinalIgnoreCase)));
    }
}
