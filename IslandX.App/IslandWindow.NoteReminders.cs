using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Reminders written in notes ("remind 3pm call Ravi"), or made with the New reminder form (which writes such a
/// line in the Reminders note): each shows on the island once, when it is due, and as a Windows notification;
/// a repeating one ("remind every day 9am stand-up") again on its next day. A click on the reminder opens its note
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
            var at = state.At;
            NoteReminder.Advance(state, now);
            _lastReminderLine = state.Line;
            if (ReminderNotification.Show(text, at) is { } refused && !_reminderToastRefused)
            {
                _reminderToastRefused = true; // Logged once: it is the same reason every time.
                LogMessage?.Invoke($"Reminder notification: {refused}");
            }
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

    bool _reminderToastRefused;

    /// <summary>The line of the reminder shown last, for a click on its Windows notification.</summary>
    string? _lastReminderLine;

    /// <summary>
    /// A click on a reminder's Windows notification (relayed by the IslandX that Windows started for it):
    /// the dashboard opens on the note of the last reminder, as a click on the island would.
    /// </summary>
    public void OpenLastReminder()
    {
        if (!IsVisible || !_s.DashboardEnabled || _lastReminderLine is not { } line)
        {
            return;
        }
        Expand(pinned: true, dashboard: true);
        OpenNoteReminder(line);
    }

    /// <summary>The first line of the note the New reminder form adds its reminders to.</summary>
    const string RemindersNoteTitle = "# Reminders";

    /// <summary>
    /// A reminder from the New reminder form: its line goes at the end of the Reminders note (made the first
    /// time), which then opens, so the reminder can be read, changed or deleted like any other line.
    /// </summary>
    /// <returns>False when there was no room for that note.</returns>
    bool AddReminderLine(string line)
    {
        var note = _notes.Notes.FirstOrDefault(n => n.Text.TrimStart().Split('\n')[0].Trim() == RemindersNoteTitle);
        if (note is null || note.Text.Length + line.Length + 1 > NotesFile.MaxLength)
        {
            return NewNote($"{RemindersNoteTitle}\n{line}") is not null; // None yet (or that one is full): syncs, saves and opens a new one.
        }
        note.Text = $"{note.Text.TrimEnd()}\n{line}";
        note.Updated = DateTimeOffset.Now;
        if (NoteReminder.Sync(note, DateTime.Now))
        {
            UpdateNoteReminderTimer();
        }
        View.Dashboard.SetNotes(SortedNotes(), note, DateTimeOffset.Now);
        ScheduleNotesSave();
        return true;
    }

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
