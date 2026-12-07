namespace IslandX.Core;

public sealed record ClipboardItem(string Text, DateTimeOffset Copied);

/// <summary>
/// Text copied while clipboard history is on. Memory only: it is never
/// written to disk and is gone when IslandX exits.
/// </summary>
public sealed class ClipboardHistory
{
    public const int MaxItems = 25;

    /// <summary>Longer texts are kept up to this length (a huge copy shouldn't hold megabytes).</summary>
    public const int MaxLength = 20_000;

    readonly List<ClipboardItem> _items = [];

    /// <summary>Newest first.</summary>
    public IReadOnlyList<ClipboardItem> Items => _items;

    /// <summary>Adds a copy; the same text again moves to the top. Returns false if it was ignored (empty).</summary>
    public bool Add(string? text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        if (text.Length > MaxLength)
        {
            text = text[..MaxLength];
        }
        _items.RemoveAll(i => i.Text == text);
        _items.Insert(0, new ClipboardItem(text, now));
        if (_items.Count > MaxItems)
        {
            _items.RemoveRange(MaxItems, _items.Count - MaxItems);
        }
        return true;
    }

    public void Remove(ClipboardItem item) => _items.Remove(item);

    public void Clear() => _items.Clear();

    /// <summary>One line for a list: whitespace collapsed, cut at <paramref name="max"/> characters.</summary>
    public static string Preview(string text, int max = 80)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length > max ? line[..max] + "…" : line;
    }

    /// <summary>"now", "4m", "23h", "3d".</summary>
    public static string Ago(TimeSpan age) =>
        age.TotalMinutes < 1 ? "now"
        : age.TotalHours < 1 ? $"{(int)age.TotalMinutes}m"
        : age.TotalDays < 1 ? $"{(int)age.TotalHours}h"
        : $"{(int)age.TotalDays}d";
}
