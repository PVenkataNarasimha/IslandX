namespace IslandX.Core;

/// <summary>What a clipboard history item holds.</summary>
public enum ClipKind { Text, Picture, Files }

/// <summary>
/// A copied picture as IslandX keeps it: already made smaller (at most
/// <see cref="ClipboardHistory.MaxPictureSide"/> pixels on its longer side) and compressed
/// (PNG or JPEG) in <see cref="Data"/>. <see cref="Hash"/> names its pixels, so copying the
/// same picture again moves it to the top instead of adding it twice.
/// </summary>
public sealed record ClipPicture(byte[] Data, int Width, int Height, string Hash);

/// <summary>One copy in the history: text, a picture or a list of files. Compared by reference.</summary>
public sealed class ClipboardItem
{
    internal ClipboardItem(ClipKind kind, string text, IReadOnlyList<string> files, ClipPicture? picture, DateTimeOffset copied)
    {
        Kind = kind;
        Text = text;
        Files = files;
        Picture = picture;
        Copied = copied;
    }

    public ClipKind Kind { get; }

    /// <summary>The copied text; empty for pictures and files.</summary>
    public string Text { get; }

    /// <summary>Full paths, in the order they were copied; empty unless <see cref="Kind"/> is Files.</summary>
    public IReadOnlyList<string> Files { get; }

    public ClipPicture? Picture { get; }

    public DateTimeOffset Copied { get; }

    /// <summary>Pinned items are listed first and never pushed out by new copies.</summary>
    public bool Pinned { get; internal set; }

    /// <summary>The app it was copied in marked it to stay on this PC: it doesn't go to the phone.</summary>
    public bool OnlyHere { get; internal init; }

    /// <summary>One line for a list: the text, "report.pdf + 2 more" or "Picture · 1600 × 900".</summary>
    public string Label => Kind switch
    {
        ClipKind.Files => Files.Count == 1 ? ClipboardHistory.FileName(Files[0]) : $"{ClipboardHistory.FileName(Files[0])} + {Files.Count - 1} more",
        ClipKind.Picture => $"Picture · {Picture!.Width} × {Picture.Height}",
        _ => ClipboardHistory.Preview(Text),
    };

    /// <summary>The same copy again: same text, same files (case ignored, as Windows does) or same pixels.</summary>
    internal bool SameAs(ClipboardItem other) => Kind == other.Kind && Kind switch
    {
        ClipKind.Files => Files.SequenceEqual(other.Files, StringComparer.OrdinalIgnoreCase),
        ClipKind.Picture => Picture!.Hash == other.Picture!.Hash,
        _ => Text == other.Text,
    };
}

/// <summary>
/// What was copied while clipboard history is on: text, pictures and copied files.
/// Kept in memory only and gone when IslandX exits, except pinned text and file lists,
/// which <see cref="SavePins"/> hands over to be saved on this PC (never pictures, never
/// the rest of the history).
/// </summary>
public sealed class ClipboardHistory
{
    /// <summary>Copies kept besides the pinned ones; the oldest goes first.</summary>
    public const int MaxItems = 25;

    /// <summary>Pictures among those (each one can take a few megabytes): the oldest picture goes first.</summary>
    public const int MaxPictures = 5;

    /// <summary>Pinned items, which don't count toward <see cref="MaxItems"/> or <see cref="MaxPictures"/>.</summary>
    public const int MaxPinned = 10;

    /// <summary>Longer texts are kept up to this length (a huge copy shouldn't hold megabytes).</summary>
    public const int MaxLength = 20_000;

    /// <summary>File lists are kept up to this many paths (selecting a whole drive and copying shouldn't hold them all).</summary>
    public const int MaxFiles = 1000;

    /// <summary>Pictures are made smaller than this on their longer side before they are kept.</summary>
    public const int MaxPictureSide = 1600;

    readonly List<ClipboardItem> _pinned = [];
    readonly List<ClipboardItem> _recent = [];
    List<ClipboardItem>? _items;

    /// <summary>Pinned first (the last pinned on top), then the rest newest first.</summary>
    public IReadOnlyList<ClipboardItem> Items => _items ??= [.. _pinned, .. _recent];

    /// <summary>False when <see cref="MaxPinned"/> items are pinned already.</summary>
    public bool CanPin => _pinned.Count < MaxPinned;

    /// <summary>Adds copied text; the same text again moves to the top. Returns false if it was ignored (empty).</summary>
    /// <param name="onlyHere">See <see cref="ClipboardItem.OnlyHere"/>.</param>
    public bool Add(string? text, DateTimeOffset now, bool onlyHere = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        if (text.Length > MaxLength)
        {
            text = text[..MaxLength];
        }
        return Add(new ClipboardItem(ClipKind.Text, text, [], null, now) { OnlyHere = onlyHere });
    }

    /// <summary>Adds copied files (full paths); the same files again move to the top. Returns false if there were none.</summary>
    public bool AddFiles(IEnumerable<string>? paths, DateTimeOffset now)
    {
        var files = CleanPaths(paths);
        return files.Count > 0 && Add(new ClipboardItem(ClipKind.Files, "", files, null, now));
    }

    /// <summary>Adds a copied picture; the same pixels again move to the top. Returns false if it was ignored (empty).</summary>
    public bool AddPicture(ClipPicture? picture, DateTimeOffset now)
    {
        if (picture is null || picture.Data.Length == 0 || picture.Width <= 0 || picture.Height <= 0)
        {
            return false;
        }
        return Add(new ClipboardItem(ClipKind.Picture, "", [], picture, now));
    }

    /// <summary>The kept picture with these pixels, if any: a picture copied again needn't be compressed again.</summary>
    public ClipPicture? FindPicture(string hash) =>
        Items.FirstOrDefault(i => i.Kind == ClipKind.Picture && i.Picture!.Hash == hash)?.Picture;

    /// <summary>A copy of a pinned item stays where it is; anything else goes on top of the unpinned ones.</summary>
    bool Add(ClipboardItem item)
    {
        if (_pinned.Any(item.SameAs))
        {
            return false; // Already kept, at the top.
        }
        _recent.RemoveAll(item.SameAs);
        _recent.Insert(0, item);
        Trim();
        return true;
    }

    /// <summary>Pins an item so it stays first and is never pushed out. False when it isn't in the list or <see cref="MaxPinned"/> are pinned.</summary>
    public bool Pin(ClipboardItem item)
    {
        if (item.Pinned)
        {
            return _pinned.Contains(item);
        }
        if (!CanPin || !_recent.Remove(item))
        {
            return false;
        }
        item.Pinned = true;
        _pinned.Insert(0, item);
        _items = null;
        return true;
    }

    /// <summary>
    /// Puts a pinned item back among the other copies, where its copy time places it.
    /// Limits apply again from then on, so an old item can drop out at once.
    /// </summary>
    public bool Unpin(ClipboardItem item)
    {
        if (!_pinned.Remove(item))
        {
            return false;
        }
        item.Pinned = false;
        int at = _recent.FindIndex(i => i.Copied < item.Copied);
        _recent.Insert(at < 0 ? _recent.Count : at, item);
        Trim();
        return true;
    }

    public void Remove(ClipboardItem item)
    {
        if (_pinned.Remove(item) | _recent.Remove(item))
        {
            _items = null;
        }
    }

    /// <summary>Forgets every copy that isn't pinned (the page's "Clear all").</summary>
    public void ClearUnpinned()
    {
        _recent.Clear();
        _items = null;
    }

    /// <summary>Forgets everything, pins included.</summary>
    public void Clear()
    {
        _pinned.Clear();
        _recent.Clear();
        _items = null;
    }

    /// <summary>The pinned text and file lists to save, top first. Pinned pictures are left out: they stay in memory only.</summary>
    public ClipPinsFile SavePins() => new()
    {
        Pins = _pinned.Where(i => i.Kind != ClipKind.Picture)
            .Select(i => new SavedClip { Text = i.Kind == ClipKind.Text ? i.Text : null, Files = i.Kind == ClipKind.Files ? [.. i.Files] : null, Copied = i.Copied, OnlyHere = i.OnlyHere })
            .ToList(),
    };

    /// <summary>
    /// Puts pins saved by <see cref="SavePins"/> back, below any pinned since. The file is untrusted:
    /// empty and repeated entries are skipped, and lengths and counts capped as for new copies.
    /// </summary>
    public void RestorePins(ClipPinsFile? file)
    {
        foreach (var saved in file?.Pins ?? [])
        {
            if (!CanPin)
            {
                break;
            }
            ClipboardItem? item = null;
            if (saved?.Files is { } paths && CleanPaths(paths) is { Count: > 0 } files)
            {
                item = new ClipboardItem(ClipKind.Files, "", files, null, saved.Copied);
            }
            else if (!string.IsNullOrWhiteSpace(saved?.Text))
            {
                string text = saved.Text.Length > MaxLength ? saved.Text[..MaxLength] : saved.Text;
                item = new ClipboardItem(ClipKind.Text, text, [], null, saved.Copied) { OnlyHere = saved.OnlyHere };
            }
            if (item is null || _pinned.Any(item.SameAs))
            {
                continue;
            }
            _recent.RemoveAll(item.SameAs);
            item.Pinned = true;
            _pinned.Add(item);
            _items = null;
        }
    }

    /// <summary>Drops the oldest pictures past <see cref="MaxPictures"/>, then the oldest copies past <see cref="MaxItems"/>.</summary>
    void Trim()
    {
        int pictures = 0;
        _recent.RemoveAll(i => i.Kind == ClipKind.Picture && ++pictures > MaxPictures);
        if (_recent.Count > MaxItems)
        {
            _recent.RemoveRange(MaxItems, _recent.Count - MaxItems);
        }
        _items = null;
    }

    static List<string> CleanPaths(IEnumerable<string>? paths) =>
        (paths ?? []).Where(p => !string.IsNullOrWhiteSpace(p) && p.Length <= 32_767).Take(MaxFiles).ToList();

    /// <summary>The last part of a path: "report.pdf", or "Photos" for a folder ("C:\Photos\").</summary>
    public static string FileName(string path)
    {
        string trimmed = path.TrimEnd('\\', '/');
        int slash = trimmed.LastIndexOfAny(['\\', '/']);
        return slash >= 0 && slash < trimmed.Length - 1 ? trimmed[(slash + 1)..] : path; // A drive stays "C:\".
    }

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

/// <summary>
/// Pinned clipboard text and file lists on this PC (clipboard-pins.json), so pins survive a restart.
/// Nothing else from the history is saved, and pictures never are. The file is untrusted: see
/// <see cref="ClipboardHistory.RestorePins"/>.
/// </summary>
public sealed class ClipPinsFile
{
    public List<SavedClip> Pins { get; set; } = [];
}

/// <summary>One saved pin: <see cref="Text"/> or <see cref="Files"/>.</summary>
public sealed class SavedClip
{
    public string? Text { get; set; }
    public List<string>? Files { get; set; }
    public DateTimeOffset Copied { get; set; }
    public bool OnlyHere { get; set; }
}
