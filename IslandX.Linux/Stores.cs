using System.Text.Json;
using Avalonia.Threading;
using IslandX.Core;

namespace IslandX.Linux;

/// <summary>
/// The user's notes (~/.local/share/IslandX/notes.json, the same format as on Windows). Saved a moment
/// after the last key; <see cref="Flush"/> saves at once when IslandX stops.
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
    }

    public List<Note> All => _file.Notes;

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
        _save.Stop();
        _save.Start();
    }

    public void Remove(Note note)
    {
        All.Remove(note);
        Flush();
    }

    public void Flush()
    {
        _save.Stop();
        try
        {
            // An empty note isn't worth keeping.
            IslandJson.WriteFile(_path, new NotesFile { Notes = [.. All.Where(n => n.Text.Trim().Length > 0)] });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"IslandX: notes not saved ({e.Message}).");
        }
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

    public static void PutAside(string path, string why)
    {
        string kept = $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}.damaged";
        File.Move(path, kept);
        Console.Error.WriteLine($"IslandX: {Path.GetFileName(path)} can't be read ({why}); kept as {kept}.");
    }
}
