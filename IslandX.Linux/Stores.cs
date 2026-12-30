using System.Text.Json;
using Avalonia.Threading;
using IslandX.Core;

namespace IslandX.Linux;

/// <summary>
/// The user's notes (~/.local/share/IslandX/notes.json, the same format as on Windows) and the reminders
/// written in them. Saved a moment after the last key; <see cref="Flush"/> saves at once when IslandX stops.
/// </summary>
sealed class NotesStore
{
    readonly string _path = Path.Combine(SettingsStore.DefaultDirectory, "notes.json");
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly NotesFile _file;

    public NotesStore()
    {
        _file = SafeFile.Read<NotesFile>(_path)?.Normalize() ?? new NotesFile();
        _save.Tick += (_, _) => Flush();
        var now = DateTime.Now;
        foreach (var note in All)
        {
            NoteReminder.Sync(note, now);
            // Missed by a long way while IslandX wasn't running: too late to be useful. A repeating one waits for its next day.
            foreach (var r in note.Reminders.Where(r => !r.Shown && r.At < now - NoteReminder.Late))
            {
                NoteReminder.Advance(r, now);
            }
        }
    }

    public List<Note> All => _file.Notes;

    public NotesFile File => _file;

    /// <summary>The notes were just saved: a moment after a change.</summary>
    public event Action? Saved;

    /// <summary>A "remind" line was written, changed or snoozed.</summary>
    public event Action? RemindersChanged;

    /// <summary>A reminder is still to come, so the clock has to be watched.</summary>
    public bool HasReminders => All.Any(n => n.Reminders.Any(r => !r.Shown));

    public bool IsReminderDue => All.Any(n => NoteReminder.Due(n, DateTime.Now).Any());

    /// <summary>The reminder due first, its line and what it says; it counts as shown from then on.</summary>
    public (string Line, string Text)? TakeDueReminder()
    {
        var now = DateTime.Now;
        if (All.SelectMany(n => NoteReminder.Due(n, now)).OrderBy(d => d.State.At).FirstOrDefault() is not { State: { } state } due)
        {
            return null;
        }
        NoteReminder.Advance(state, now);
        SaveSoon();
        return (state.Line, due.Text);
    }

    public void Snooze(Note note, string line)
    {
        if (NoteReminder.Snooze(note, line, DateTime.Now))
        {
            SaveSoon();
            RemindersChanged?.Invoke();
        }
    }

    /// <summary>A new empty note at the top; null when there are too many.</summary>
    public Note? Add()
    {
        if (All.Count >= NotesFile.MaxNotes)
        {
            return null;
        }
        var note = new Note { Updated = DateTimeOffset.Now };
        All.Insert(0, note);
        return note;
    }

    public void Edit(Note note, string text)
    {
        note.Text = text;
        note.Updated = DateTimeOffset.Now;
        SaveSoon();
        if (NoteReminder.Sync(note, DateTime.Now))
        {
            RemindersChanged?.Invoke();
        }
    }

    /// <summary>The phone changed this note, or deleted it.</summary>
    public void ChangedOnPhone(Note note)
    {
        NoteReminder.Sync(note, DateTime.Now);
        SaveSoon();
        RemindersChanged?.Invoke();
    }

    public void Remove(Note note)
    {
        All.Remove(note);
        Flush();
    }

    public void SaveSoon()
    {
        _save.Stop();
        _save.Start();
    }

    public void Flush()
    {
        _save.Stop();
        // An empty note isn't worth keeping.
        SafeFile.Write(_path, new NotesFile { Id = _file.Id, Notes = [.. All.Where(n => n.Text.Trim().Length > 0)] });
        Saved?.Invoke();
    }
}

static class SafeFile
{
    /// <summary>Null when there is no file. A damaged one is put aside (".damaged"), never overwritten.</summary>
    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), IslandJson.Options);
        }
        catch (JsonException e)
        {
            PutAside(path, e.Message);
            return null;
        }
    }

    /// <summary>A full disk or a read-only folder is said in the log, not a reason to stop.</summary>
    public static void Write<T>(string path, T value)
    {
        try
        {
            IslandJson.WriteFile(path, value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"IslandX: {Path.GetFileName(path)} not saved ({e.Message}).");
        }
    }

    public static void PutAside(string path, string why)
    {
        string kept = $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}.damaged";
        File.Move(path, kept);
        Console.Error.WriteLine($"IslandX: {Path.GetFileName(path)} can't be read ({why}); kept as {kept}.");
    }
}
