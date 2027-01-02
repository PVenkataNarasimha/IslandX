namespace IslandX.Core;

public sealed class Note
{
    /// <summary>Made once: the same note on the phone has the same id.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Text { get; set; } = "";
    public DateTimeOffset Updated { get; set; }

    /// <summary>Pinned notes stay at the top of the list.</summary>
    public bool Pinned { get; set; }

    /// <summary>The note's "remind …" lines with the time each is due, kept so a restart neither repeats nor moves them.</summary>
    public List<NoteReminderState> Reminders { get; set; } = [];
}

/// <summary>One "remind …" line of a note: when it is due, and whether the island showed it.</summary>
public sealed class NoteReminderState
{
    public string Line { get; set; } = "";
    public DateTime At { get; set; }
    public bool Shown { get; set; }
}

/// <summary>How often a reminder made with the New reminder form comes back.</summary>
public enum ReminderRepeat { Once, Daily, Weekdays, Weekly }

/// <summary>
/// A reminder written in a note: "remind 3pm call Ravi", "remind tomorrow 9:30 standup", "remind in 20 min tea",
/// on a date: "remind 25 Dec 9am cake", "remind 9am on dec 25 2027 cake",
/// or one that repeats: "remind every day 9am stand-up", "remind every monday 10am report", "remind weekdays 6pm leave".
/// </summary>
/// <param name="RepeatDays">The days of the week a repeating reminder comes back on, one bit per day
/// (1 &lt;&lt; (int)DayOfWeek.Monday for Monday); 0 for a reminder that shows once.</param>
public sealed partial record NoteReminder(DateTime At, string Text, int RepeatDays = 0)
{
    /// <summary>A reminder that was missed by more than this (IslandX wasn't running) is dropped, not shown late.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromHours(1);

    /// <summary>How long Snooze puts a reminder off for.</summary>
    public static readonly TimeSpan SnoozeTime = TimeSpan.FromMinutes(10);

    const int EveryDay = 0b111_1111, Weekdays = 0b011_1110, Weekends = 0b100_0001;

    /// <summary>True when the reminder comes back on its days instead of showing once.</summary>
    public bool Repeats => RepeatDays != 0;

    /// <summary>
    /// The reminder in <paramref name="line"/>, timed from <paramref name="now"/>: a clock time without a day is the next
    /// time it comes round, and a repeating one is its next time after now. Null for any other line, and for a done
    /// checklist item ("[x] remind …").
    /// </summary>
    public static NoteReminder? Parse(string? line, DateTime now)
    {
        var t = (line ?? "").Trim();
        if (t.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        foreach (var mark in new[] { "[ ]", "•", "-", "*" })
        {
            if (t.StartsWith(mark, StringComparison.Ordinal))
            {
                t = t[mark.Length..].TrimStart();
            }
        }
        var m = Pattern().Match(t);
        if (!m.Success)
        {
            return null;
        }
        DateTime at;
        int repeat = m.Groups["every"].Success ? RepeatDaysOf(m.Groups["every"].Value) : 0;
        if (m.Groups["every"].Success && (repeat == 0 || m.Groups["n"].Success))
        {
            return null; // "every" with no day it knows, or with "in 20 min": not a reminder it can keep.
        }
        bool dated = m.Groups["mon"].Success;
        if (dated && (m.Groups["every"].Success || m.Groups["n"].Success || m.Groups["day"].Success || m.Groups["day2"].Success))
        {
            return null; // A date with "every", "in 20 min", "today" or "tomorrow": two answers to "when".
        }
        if (m.Groups["n"].Success)
        {
            int n = int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (n == 0)
            {
                return null;
            }
            bool hours = m.Groups["u"].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase); // "2 Hours" too.
            at = now + (hours ? TimeSpan.FromHours(n) : TimeSpan.FromMinutes(n));
        }
        else
        {
            int hour = int.Parse(m.Groups["h"].Value, System.Globalization.CultureInfo.InvariantCulture);
            int minute = m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            string ap = m.Groups["ap"].Value.Replace(".", "").ToLowerInvariant();
            if (ap.Length > 0)
            {
                if (hour is < 1 or > 12)
                {
                    return null;
                }
                hour = hour % 12 + (ap == "pm" ? 12 : 0);
            }
            if (hour > 23 || minute > 59)
            {
                return null;
            }
            string day = (m.Groups["day"].Success ? m.Groups["day"].Value : m.Groups["day2"].Value).ToLowerInvariant();
            at = now.Date.AddHours(hour).AddMinutes(minute);
            if (dated)
            {
                if (DateOf(m, now) is not { } date)
                {
                    return null; // 31 Feb, or a year out of range.
                }
                at = date.AddHours(hour).AddMinutes(minute);
            }
            else if (repeat != 0)
            {
                at = NextOn(repeat, new TimeSpan(hour, minute, 0), now);
            }
            else if (day == "tomorrow")
            {
                at = at.AddDays(1);
            }
            else if (day.Length == 0 && at <= now)
            {
                at = at.AddDays(1); // "remind 9am" written after 9: tomorrow's 9.
            }
        }
        string text = m.Groups["text"].Value.Trim();
        return new NoteReminder(at, text.Length > 0 ? text : "Reminder", repeat);
    }

    /// <summary>
    /// The day in a dated reminder ("25 dec", "dec 25th 2027"). Without a year it is the next such day: this year's,
    /// or next year's once this year's has gone. Null for a day the month doesn't have.
    /// </summary>
    static DateTime? DateOf(System.Text.RegularExpressions.Match m, DateTime now)
    {
        int month = Array.IndexOf(MonthNames, m.Groups["mon"].Value[..3].ToLowerInvariant()) + 1;
        int day = int.Parse(m.Groups["dd"].Value, System.Globalization.CultureInfo.InvariantCulture);
        bool hasYear = m.Groups["yy"].Success;
        int year = hasYear ? int.Parse(m.Groups["yy"].Value, System.Globalization.CultureInfo.InvariantCulture) : now.Year;
        DateTime? Make(int y) => y is >= 1 and <= 9998 && day >= 1 && day <= DateTime.DaysInMonth(y, month) ? new DateTime(y, month, day) : null;
        var date = Make(year);
        for (int next = year + 1; !hasYear && (date is null || date < now.Date) && next <= year + 8; next++)
        {
            date = Make(next); // Gone this year (or 29 Feb in another year): the next one.
        }
        return date;
    }

    /// <summary>Short month names, January first.</summary>
    static readonly string[] MonthNames = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary>
    /// The note line for a reminder made with the New reminder form, in the same words people type:
    /// "remind 25 Dec 2026 9:30am call Ravi", "remind every day 9am stand-up", "remind weekdays 6pm leave",
    /// "remind every wednesday 7am gym" (weekly: on <paramref name="at"/>'s day). <see cref="Parse"/> reads it back
    /// to the same time and text: text that would read as part of the time goes after a " - ".
    /// </summary>
    public static string Line(DateTime at, string text, ReminderRepeat repeat)
    {
        string what = string.Join(" ", (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (what.Length == 0)
        {
            what = "Reminder";
        }
        int h12 = at.Hour % 12 == 0 ? 12 : at.Hour % 12;
        string time = (at.Minute == 0 ? $"{h12}" : $"{h12}:{at.Minute:00}") + (at.Hour < 12 ? "am" : "pm");
        string when = repeat switch
        {
            ReminderRepeat.Daily => "every day",
            ReminderRepeat.Weekdays => "weekdays",
            ReminderRepeat.Weekly => "every " + at.DayOfWeek.ToString().ToLowerInvariant(),
            _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{at.Day} {char.ToUpperInvariant(MonthNames[at.Month - 1][0])}{MonthNames[at.Month - 1][1..]} {at.Year}"),
        };
        string line = $"remind {when} {time} {what}";
        return Parse(line, at.AddMinutes(-1))?.Text == what ? line : $"remind {when} {time} - {what}";
    }

    /// <summary>A time of day as people type it: "9", "9am", "9:30 pm", "21:30", "9.30". False for anything else.</summary>
    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = default;
        var m = TimePattern().Match((text ?? "").Trim());
        if (!m.Success)
        {
            return false;
        }
        int hour = int.Parse(m.Groups["h"].Value, System.Globalization.CultureInfo.InvariantCulture);
        int minute = m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (m.Groups["ap"].Success)
        {
            if (hour is < 1 or > 12)
            {
                return false;
            }
            hour = hour % 12 + (char.ToLowerInvariant(m.Groups["ap"].Value[0]) == 'p' ? 12 : 0);
        }
        if (hour > 23 || minute > 59)
        {
            return false;
        }
        time = new TimeSpan(hour, minute, 0);
        return true;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<ap>a\.?m\.?|p\.?m\.?)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex TimePattern();

    /// <summary>
    /// The first <paramref name="time"/> of day on one of <paramref name="days"/> that comes after <paramref name="after"/>.
    /// It counts calendar days on the wall clock, so a daily 9:00 stays at 9:00 when the clocks change.
    /// A time the clocks skip (2:30 on the night they go forward) is due as soon as the clock passes it.
    /// </summary>
    public static DateTime NextOn(int days, TimeSpan time, DateTime after)
    {
        for (int i = 0; i <= 7; i++)
        {
            var date = after.Date.AddDays(i);
            var at = date + time;
            if ((days & (1 << (int)date.DayOfWeek)) != 0 && at > after)
            {
                return at;
            }
        }
        throw new ArgumentOutOfRangeException(nameof(days), "No day of the week is set.");
    }

    /// <summary>
    /// The days in "every …": "day", "daily", "weekday(s)", "weekend(s)", or day names in full or short
    /// ("monday", "mon", "tues", "thurs"), several joined by commas, "and", "&amp;" or "/". 0 when none is known.
    /// </summary>
    static int RepeatDaysOf(string every)
    {
        var w = every.ToLowerInvariant();
        if (w is "day" or "days" or "daily")
        {
            return EveryDay;
        }
        if (w.StartsWith("weekday", StringComparison.Ordinal))
        {
            return Weekdays;
        }
        if (w.StartsWith("weekend", StringComparison.Ordinal))
        {
            return Weekends;
        }
        int days = 0;
        foreach (var name in w.Split([' ', ',', '&', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            int i = Array.IndexOf(DayNames, name.Length >= 3 ? name[..3] : name);
            days |= i >= 0 ? 1 << i : 0; // "and" is not a day.
        }
        return days;
    }

    /// <summary>Short day names in DayOfWeek order (Sunday first).</summary>
    static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    /// <summary>
    /// The island has shown <paramref name="reminder"/> (or it was missed): a repeating one moves on to its next time
    /// after <paramref name="now"/>, any other is done with.
    /// </summary>
    public static void Advance(NoteReminderState reminder, DateTime now)
    {
        if (Parse(reminder.Line, now) is { Repeats: true } next)
        {
            reminder.At = next.At;
            reminder.Shown = false;
        }
        else
        {
            reminder.Shown = true;
        }
    }

    /// <summary>
    /// Snooze: the reminder on <paramref name="line"/> of <paramref name="note"/> shows again <see cref="SnoozeTime"/>
    /// after <paramref name="now"/>. A repeating one then carries on from its usual time. False when the line is gone.
    /// </summary>
    public static bool Snooze(Note note, string line, DateTime now)
    {
        if ((note.Reminders ?? []).FirstOrDefault(r => r.Line == line) is not { } reminder)
        {
            return false;
        }
        reminder.At = now + SnoozeTime;
        reminder.Shown = false;
        return true;
    }

    /// <summary>
    /// Done: ticks the reminder's line like a checklist item ("[x] remind 3pm call Ravi"), so it stays readable and
    /// never fires again. Unticking it makes it a new reminder, timed from then. The text is unchanged when the line is gone.
    /// </summary>
    public static string MarkDone(string? text, string line)
    {
        var lines = (text ?? "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim() != line)
            {
                continue;
            }
            string l = lines[i];
            int indent = l.Length - l.TrimStart().Length;
            string body = l[indent..];
            lines[i] = l[..indent] + (body.StartsWith("[ ]", StringComparison.Ordinal) ? "[x]" + body[3..] : "[x] " + body);
            return string.Join("\n", lines);
        }
        return text ?? "";
    }

    /// <summary>A day of the week, in full or short, one or many: "mon", "tues", "thursday", "fridays".</summary>
    const string DayName = @"(?:mon|tues?|wed(?:nes)?|thu(?:rs?)?|fri|sat(?:ur)?|sun)(?:day)?s?";

    /// <summary>A month, in full or short: "dec", "Dec.", "december", "sept".</summary>
    const string Month = @"(?<mon>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\.?(?![a-z])";

    /// <summary>A day of the year: "25 dec", "25th december 2027", "dec 25", "Dec 25, 2027".</summary>
    const string Date = @"(?:(?<dd>\d{1,2})(?:st|nd|rd|th)?\s+" + Month + @"|" + Month + @"\s+(?<dd>\d{1,2})(?:st|nd|rd|th)?(?![\d:.]))(?:,?\s+(?<yy>\d{4})(?![\d:.]))?";

    /// <summary>"every day", "everyday", "daily", "every weekday", "weekdays", "every mon, wed and fri".</summary>
    const string Every = @"(?:every\s*(?<every>(?:day|weekday|weekend)s?|" + DayName + @"(?:\s*(?:,|&|/|\band\b)\s*" + DayName + @")*)|(?<every>daily|weekdays|weekends))(?![a-z])";

    [System.Text.RegularExpressions.GeneratedRegex(
        @"^remind(?:\s+me)?(?:\s+(?:(?<day>today|tomorrow)|" + Every + @"|(?:on\s+)?" + Date + @"))?\s+(?:at\s+)?" +
        @"(?:in\s+(?<n>\d{1,3})\s*(?<u>minutes?|mins?|m|hours?|hrs?|h)\b|(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<ap>a\.?m\.?|p\.?m\.?)(?![a-z])|(?<h>\d{1,2})[:.](?<m>\d{2}))" +
        @"(?:\s+(?:(?<day2>today|tomorrow)\b|" + Every + @"|on\s+" + Date + @"))?\s*(?:(?:to|-|:|,)\s+)?(?<text>.*)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Pattern();

    /// <summary>
    /// Brings <paramref name="note"/>'s reminder list in line with its text: a new "remind" line is timed from now,
    /// a line already known keeps its time, and lines that are gone are forgotten. True when anything changed.
    /// </summary>
    public static bool Sync(Note note, DateTime now)
    {
        note.Reminders ??= [];
        var lines = (note.Text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList();
        var kept = new List<NoteReminderState>();
        foreach (var line in lines)
        {
            if (note.Reminders.FirstOrDefault(r => r.Line == line) is { } known)
            {
                kept.Add(known);
            }
            else if (Parse(line, now) is { } fresh)
            {
                kept.Add(new NoteReminderState { Line = line, At = fresh.At });
            }
        }
        bool changed = kept.Count != note.Reminders.Count || kept.Any(k => !note.Reminders.Contains(k));
        note.Reminders = kept;
        return changed;
    }

    /// <summary>The note's reminders due at <paramref name="now"/> and not shown yet (the text to show, from the line).</summary>
    public static IEnumerable<(NoteReminderState State, string Text)> Due(Note note, DateTime now) =>
        (note.Reminders ?? []).Where(r => !r.Shown && r.At <= now)
            .Select(r => (r, Parse(r.Line, r.At)?.Text ?? r.Line));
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

/// <summary>The notes (notes.json); on a linked phone too, see <see cref="PhoneSync"/>. The file is untrusted: sizes are capped when read.</summary>
public sealed class NotesFile
{
    public const int MaxNotes = 200;

    /// <summary>Said when there is no room for another.</summary>
    public static readonly string Full = $"{MaxNotes} notes is the most. Delete one first.";

    public const int MaxLength = 100_000;

    /// <summary>
    /// Names this set of notes to a phone. When the file is lost there is a new one: the phone then doesn't take the
    /// missing notes for deleted ones, and puts its own back.
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public List<Note> Notes { get; set; } = [];

    public NotesFile Normalize()
    {
        Id = IsId(Id) ? Id : Guid.NewGuid().ToString("N");
        Notes = (Notes ?? []).Where(n => n is not null).Take(MaxNotes).ToList();
        var ids = new HashSet<string>();
        foreach (var n in Notes)
        {
            if (!IsId(n.Id) || !ids.Add(n.Id))
            {
                ids.Add(n.Id = Guid.NewGuid().ToString("N"));
            }
            n.Reminders = (n.Reminders ?? []).Where(r => r is not null).Take(100).ToList();
            n.Text ??= "";
            if (n.Text.Length > MaxLength)
            {
                n.Text = n.Text[..MaxLength];
            }
        }
        return this;
    }

    static bool IsId(string? id) => id is { Length: > 0 and <= 64 };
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

    /// <summary>The checklist items of a note, in order: the line they are on, done or not, and their text.</summary>
    public static IReadOnlyList<(int Line, bool Done, string Text)> Tasks(string? text)
    {
        var tasks = new List<(int, bool, string)>();
        var lines = (text ?? "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i].TrimStart();
            bool open = l.StartsWith("[ ]", StringComparison.Ordinal);
            if (open || l.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))
            {
                tasks.Add((i, !open, l[3..].Trim()));
            }
        }
        return tasks;
    }

    /// <summary>Ticks or unticks the checklist item on line <paramref name="line"/>; a plain line becomes an open item.</summary>
    public static string ToggleTask(string? text, int line)
    {
        var lines = (text ?? "").Split('\n');
        if (line < 0 || line >= lines.Length)
        {
            return text ?? "";
        }
        string l = lines[line];
        int indent = l.Length - l.TrimStart().Length;
        string body = l[indent..];
        lines[line] = l[..indent] + (body.StartsWith("[ ]", StringComparison.Ordinal) ? "[x]" + body[3..]
            : body.StartsWith("[x]", StringComparison.OrdinalIgnoreCase) ? "[ ]" + body[3..]
            : "[ ] " + body);
        return string.Join("\n", lines);
    }

    /// <summary>The line number the caret at <paramref name="index"/> is on.</summary>
    public static int LineAt(string? text, int index)
    {
        text ??= "";
        index = Math.Clamp(index, 0, text.Length);
        int line = 0;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }
        return line;
    }

    /// <summary>Words in a note, ignoring the formatting marks.</summary>
    public static int Words(string? text) =>
        (text ?? "").Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Count(w => w.Trim('#', '*', '_', '~', '•', '-', '[', ']', 'x', 'X').Length > 0 || w.Length > 3);
}
