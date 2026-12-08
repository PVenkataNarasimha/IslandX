namespace IslandX.Core;

public sealed class Note
{
    public string Text { get; set; } = "";
    public DateTimeOffset Updated { get; set; }

    /// <summary>Pinned notes stay at the top of the list.</summary>
    public bool Pinned { get; set; }
}

/// <summary>What a note's card shows: its first line, and checklist progress for "[ ]" / "[x]" lines.</summary>
public readonly record struct NoteSummary(string Title, int Done, int Total)
{
    public static NoteSummary Of(string? text)
    {
        string title = "";
        int done = 0, total = 0;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimStart('-', '*', '•', '#', ' ');
            bool open = line.StartsWith("[ ]", StringComparison.Ordinal);
            bool closed = line.StartsWith("[x]", StringComparison.OrdinalIgnoreCase);
            if (open || closed)
            {
                total++;
                done += closed ? 1 : 0;
                line = line[3..].Trim();
            }
            if (title.Length == 0 && line.Length > 0)
            {
                title = line;
            }
        }
        return new NoteSummary(title.Length > 0 ? title : "Empty note", done, total);
    }
}

/// <summary>Notes on this PC only (notes.json). The file is untrusted: sizes are capped when read.</summary>
public sealed class NotesFile
{
    public const int MaxNotes = 200;
    public const int MaxLength = 100_000;

    public List<Note> Notes { get; set; } = [];

    public NotesFile Normalize()
    {
        Notes = (Notes ?? []).Where(n => n is not null).Take(MaxNotes).ToList();
        foreach (var n in Notes)
        {
            n.Text ??= "";
            if (n.Text.Length > MaxLength)
            {
                n.Text = n.Text[..MaxLength];
            }
        }
        return this;
    }
}

/// <summary>
/// The note editor's formatting buttons. Notes stay plain text with light marks that read well anywhere:
/// "# " and "## " headings, "• " bullets, "[ ] " checklist items, **bold**, _italic_ and ~~struck~~ text.
/// Each edit returns the new text and selection.
/// </summary>
public static class NoteFormat
{
    public readonly record struct Edit(string Text, int Start, int Length);

    /// <summary>Puts <paramref name="prefix"/> at the start of every selected line, or takes it off when all have it.
    /// Other line marks (heading, bullet, checklist) are replaced, so a line has one at a time.</summary>
    public static Edit ToggleLinePrefix(string text, int start, int length, string prefix)
    {
        text ??= "";
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        int lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        int end = start + length;
        int lineEnd = text.IndexOf('\n', length > 0 && end > start && text[end - 1] == '\n' ? end - 1 : end);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }
        var lines = text[lineStart..lineEnd].Split('\n');
        bool all = lines.All(l => l.StartsWith(prefix, StringComparison.Ordinal));
        var changed = lines.Select(l => all ? l[prefix.Length..] : prefix + Strip(l));
        string block = string.Join("\n", changed);
        string result = text[..lineStart] + block + text[lineEnd..];
        return new Edit(result, lineStart, block.Length);
    }

    static readonly string[] Marks = ["## ", "# ", "• ", "[ ] ", "[x] ", "[X] ", "- "];

    static string Strip(string line)
    {
        foreach (var m in Marks)
        {
            if (line.StartsWith(m, StringComparison.Ordinal))
            {
                return line[m.Length..];
            }
        }
        return line;
    }

    /// <summary>Wraps the selection in <paramref name="mark"/> (or unwraps it when already wrapped).
    /// With nothing selected it inserts a pair and puts the caret between them.</summary>
    public static Edit Wrap(string text, int start, int length, string mark)
    {
        text ??= "";
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        string sel = text.Substring(start, length);
        if (sel.Length >= mark.Length * 2 && sel.StartsWith(mark, StringComparison.Ordinal) && sel.EndsWith(mark, StringComparison.Ordinal))
        {
            string inner = sel[mark.Length..^mark.Length];
            return new Edit(text[..start] + inner + text[(start + length)..], start, inner.Length);
        }
        if (start >= mark.Length && start + length + mark.Length <= text.Length
            && text.Substring(start - mark.Length, mark.Length) == mark && text.Substring(start + length, mark.Length) == mark)
        {
            return new Edit(text[..(start - mark.Length)] + sel + text[(start + length + mark.Length)..], start - mark.Length, length);
        }
        return new Edit(text[..start] + mark + sel + mark + text[(start + length)..], start + mark.Length, length);
    }

    /// <summary>Words in a note, ignoring the formatting marks.</summary>
    public static int Words(string? text) =>
        (text ?? "").Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Count(w => w.Trim('#', '*', '_', '~', '•', '-', '[', ']', 'x', 'X').Length > 0 || w.Length > 3);
}
