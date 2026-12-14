using System.Windows.Threading;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// Reminders written in notes ("remind 3pm call Ravi"): each shows on the island once, when it is due, and a
/// repeating one ("remind every day 9am stand-up") again on its next day. A click on the reminder opens its note
/// with Snooze and Done. One timer every 15 seconds, only while a reminder is waiting.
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
            // Missed by a long way while IslandX wasn't running: too late to be useful. A repeating one waits for its next day.
            foreach (var r in note.Reminders.Where(r => !r.Shown && r.At < now - NoteReminder.Late))
            {
                NoteReminder.Advance(r, now);
                changed = true;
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
            NoteReminder.Advance(state, now);
            PushActivity(new IslandActivity
            {
                Kind = ReminderKind + state.Line, // Each its own: two due together both show.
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

    const string ReminderKind = "notereminder ";

    /// <summary>The line of the note reminder on the island (or that was, when a hover preview opened), if any.</summary>
    string? ReminderOnIsland => KindOnIsland is { } kind && kind.StartsWith(ReminderKind, StringComparison.Ordinal) ? kind[ReminderKind.Length..] : null;

    /// <summary>
    /// A click on a reminder: the dashboard opens on its note, with Snooze and Done above the text.
    /// The reminder itself leaves the island: it has been seen.
    /// </summary>
    void OpenNoteReminder(string line)
    {
        _activities.Drop(ReminderKind + line);
        if (_notes.Notes.FirstOrDefault(n => n.Reminders.Any(r => r.Line == line)) is not { } note)
        {
            return; // The line was changed or its note deleted since it showed.
        }
        var d = View.Dashboard;
        d.ShowPage(DashPage.Notes);
        d.SetNotes(SortedNotes(), note, DateTimeOffset.Now);
        if (NoteReminder.Parse(line, DateTime.Now) is { } reminder)
        {
            d.ShowNoteReminder(line, reminder);
        }
    }

    /// <summary>Snooze, from the note's reminder bar: it shows again in a few minutes.</summary>
    void SnoozeNoteReminder(Note note, string line)
    {
        if (NoteReminder.Snooze(note, line, DateTime.Now))
        {
            ScheduleNotesSave();
            UpdateNoteReminderTimer();
        }
    }
}
