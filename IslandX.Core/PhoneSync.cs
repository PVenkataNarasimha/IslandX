using System.Security.Cryptography;
using System.Text;

namespace IslandX.Core;

/// <summary>
/// The same notes and the same copied texts on the PC and on the phone, over the link (see <see cref="PhoneLinkServer"/>).
/// <para>
/// The PC says what it has: a list of ids, each with a fingerprint of its content, after every change. The phone works
/// out what differs, asks for that, and sends what was changed on it. A note's change or deletion comes with the
/// fingerprints the phone knew the note by: when the note is something else by now, it was changed on both sides, and
/// the PC leaves it as it is. The phone then keeps its own version as a new note, so nothing written is lost.
/// </para>
/// The notes are kept on both; the copies are the PC's clipboard history, which stays in memory on both.
/// Used on the thread that owns the notes.
/// </summary>
/// <param name="clips">The clipboard history; null while it is off.</param>
public sealed class PhoneSync(PhoneLinkServer link, Func<NotesFile> notes, Func<ClipboardHistory?> clips)
{
    List<SyncItem>? _sentNotes;

    /// <summary>The phone changed this note, or made it; it has to be saved and shown.</summary>
    public event Action<Note>? NoteChanged;

    /// <summary>The phone deleted this note.</summary>
    public event Action<Note>? NoteDeleted;

    /// <summary>The phone pinned, unpinned or deleted a copy.</summary>
    public event Action? ClipsChanged;

    /// <summary>
    /// A note's or a copy's fingerprint: SHA-256 of "1" (pinned) or "0", then the text, its lines ended by \n as on the
    /// phone. The phone works it out in the same way (Notes.kt).
    /// </summary>
    public static string Hash(string text, bool pinned = false) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes((pinned ? "1" : "0") + Lines(text))));

    static string Hash(Note note) => Hash(note.Text, note.Pinned);

    static string Lines(string text) => text.Replace("\r\n", "\n");

    /// <summary>Tells the phone which notes there are, if that changed since it heard it last.</summary>
    public void SendNotes()
    {
        if (link.Syncs)
        {
            SendNotes(answered: null, always: false);
        }
    }

    /// <param name="answered">The note whose change or deletion from the phone this answers: the phone waits for it.</param>
    void SendNotes(string? answered, bool always = true)
    {
        List<SyncItem> items = [.. notes().Notes.Select(n => new SyncItem(n.Id, Hash(n)))];
        if (always || _sentNotes is null || !items.SequenceEqual(_sentNotes))
        {
            _sentNotes = items;
            link.Send(new LinkMessage { Type = "notes", Id = answered, Items = items });
        }
    }

    /// <summary>Tells the phone which texts are in the clipboard history now, in their order.</summary>
    public void SendClips()
    {
        if (link.Syncs)
        {
            link.Send(new LinkMessage
            {
                Type = "copies",
                Items = clips() is null ? null : [.. Texts().Select(c => new SyncItem(Hash(c.Text), Pinned: c.Pinned, At: c.Copied.ToUnixTimeMilliseconds()))],
            });
        }
    }

    /// <summary>What may go to the phone. Pictures and files don't: they go as files.</summary>
    IEnumerable<ClipboardItem> Texts() => clips()?.Items.Where(c => c.Kind == ClipKind.Text && !c.OnlyHere) ?? [];

    /// <summary>One message from the phone about notes or copies.</summary>
    public void Take(LinkMessage message)
    {
        switch (message)
        {
            case { Type: "sync" }:
                SendNotes(answered: null);
                SendClips();
                break;
            case { Type: "note-get", Ids: { } ids }:
                foreach (var note in notes().Notes.Where(n => ids.Contains(n.Id)))
                {
                    link.Send(new LinkMessage { Type = "note", Id = note.Id, Text = Lines(note.Text), Pinned = note.Pinned, At = note.Updated.ToUnixTimeMilliseconds() });
                }
                break;
            case { Type: "note-put", Id: { Length: > 0 and <= 64 } id }:
                if (Put(id, message) is { } changed)
                {
                    NoteChanged?.Invoke(changed);
                }
                SendNotes(answered: id); // Also when nothing changed.
                break;
            case { Type: "note-del", Id: { } id, Ids: { } known }:
                if (notes().Notes.Find(n => n.Id == id) is { } gone && known.Contains(Hash(gone)))
                {
                    notes().Notes.Remove(gone);
                    NoteDeleted?.Invoke(gone);
                }
                SendNotes(answered: id);
                break;
            case { Type: "copy-get", Ids: { } ids }:
                foreach (var copy in Texts().Where(c => ids.Contains(Hash(c.Text))))
                {
                    link.Send(new LinkMessage { Type = "copy", Id = Hash(copy.Text), Text = Lines(copy.Text) });
                }
                break;
            case { Type: "copy-pin", Id: { } id, Pinned: { } pin }:
                ChangeCopy(id, (all, copy) => _ = pin == copy.Pinned || (pin ? all.Pin(copy) : all.Unpin(copy)));
                break;
            case { Type: "copy-del", Id: { } id }:
                ChangeCopy(id, (all, copy) => all.Remove(copy));
                break;
        }
    }

    /// <summary>A note from the phone: the changed one, or null when it can't be taken or is the same already.</summary>
    Note? Put(string id, LinkMessage put)
    {
        var all = notes().Notes;
        string text = put.Text ?? "";
        bool pinned = put.Pinned == true;
        var note = all.Find(n => n.Id == id);
        if (text.Length > NotesFile.MaxLength || (note is null && all.Count >= NotesFile.MaxNotes))
        {
            return null;
        }
        if (note is null)
        {
            note = new Note { Id = id };
            all.Insert(0, note);
        }
        else if (Hash(note) is var now && (now == Hash(text, pinned) || put.Ids?.Contains(now) != true))
        {
            return null; // The phone sent it twice, or it was changed here too.
        }
        (note.Text, note.Pinned) = (text, pinned);
        // When it was written on the phone; its clock may be wrong, but nothing is from the future.
        long latest = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        note.Updated = DateTimeOffset.FromUnixTimeMilliseconds(Math.Clamp(put.At ?? latest, 0, latest)).ToLocalTime();
        return note;
    }

    void ChangeCopy(string id, Action<ClipboardHistory, ClipboardItem> change)
    {
        if (clips() is { } all && Texts().FirstOrDefault(c => Hash(c.Text) == id) is { } copy)
        {
            change(all, copy);
            ClipsChanged?.Invoke();
        }
        SendClips();
    }
}
