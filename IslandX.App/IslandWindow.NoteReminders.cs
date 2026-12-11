using System.Windows.Threading;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// Reminders written in notes ("remind 3pm call Ravi"): each shows on the island once, when it is due.
/// One timer every 15 seconds, only while a reminder is waiting.
/// </summary>
public partial class IslandWindow
{
    readonly DispatcherTimer _noteReminderTimer = new() { Interval = TimeSpan.FromSeconds(15) };

    void InitNoteReminders()
    {
        _noteReminderTimer.Tick += (_, _) => ShowDueNoteReminders();
        var now = DateTime.Now;
        bool changed = false;
        foreach (var note in _notes.Notes)
        {
            changed |= NoteReminder.Sync(note, now);
            // Missed by a long way while IslandX wasn't running: too late to be useful.
            foreach (var r in note.Reminders.Where(r => !r.Shown && r.At < now - NoteReminder.Late))
            {
                r.Shown = changed = true;
            }
        }
        if (changed)
        {
            ScheduleNotesSave();
        }
        UpdateNoteReminderTimer();
    }

    void UpdateNoteReminderTimer()
    {
        if (_notes.Notes.Any(n => n.Reminders.Any(r => !r.Shown)))
        {
            _noteReminderTimer.Start();
            ShowDueNoteReminders(); // One due now ("remind in 0 min") shows at once.
        }
        else
        {
            _noteReminderTimer.Stop();
        }
    }

    void ShowDueNoteReminders()
    {
        if (!IsVisible || _locked || _isExpanded)
        {
            // They wait until the island can show them. While it is open an activity only queues,
            // and one queued longer than ActivityQueue.MaxWaitMs is dropped: the reminder would be lost.
            return;
        }
        var now = DateTime.Now;
        var due = _notes.Notes.SelectMany(n => NoteReminder.Due(n, now)).OrderBy(d => d.State.At).ToList();
        foreach (var (state, text) in due)
        {
            state.Shown = true;
            PushActivity(new IslandActivity
            {
                Kind = "notereminder " + state.Line, // Each its own: two due together both show.
                Priority = 3,
                Title = "Reminder",
                Value = ClipboardHistory.Preview(text, 60),
                Glyph = "\uE823",
                Duration = TimeSpan.FromSeconds(10),
                // Not DismissOnOpen: a pointer passing over the island (the hover preview) would take it away unread.
                // Opening pauses it instead, and it shows again when the island closes.
            });
        }
        if (due.Count > 0)
        {
            ScheduleNotesSave();
        }
        if (!_notes.Notes.Any(n => n.Reminders.Any(r => !r.Shown)))
        {
            _noteReminderTimer.Stop(); // All shown, or the notes they were in deleted.
        }
    }
}
