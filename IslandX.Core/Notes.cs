namespace IslandX.Core;

public sealed class Note
{
    public string Text { get; set; } = "";
    public DateTimeOffset Updated { get; set; }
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
            var line = raw.Trim().TrimStart('-', '*', ' ');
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
