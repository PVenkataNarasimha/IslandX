using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The note editor's toolbar (headings, bullets, checklist, bold, italic, strike), pin, copy and word count.</summary>
public partial class DashboardView
{
    /// <summary>The note's pin was toggled.</summary>
    public event Action<Note>? NotePinToggled;

    /// <summary>Snooze was clicked for the reminder on this line of the note.</summary>
    public event Action<Note, string>? NoteReminderSnoozed;

    /// <summary>The line of the reminder in the bar above the note, while it shows.</summary>
    string? _reminderLine;
    bool _reminderRepeats;

    void InitNoteTools()
    {
        (string Label, string Name, Func<NoteFormat.Edit> Apply)[] tools =
        [
            ("H1", "Heading", () => Line("# ")),
            ("H2", "Subheading", () => Line("## ")),
            ("•", "Bullet list", () => Line("• ")),
            ("☐", "Checklist", () => Line("[ ] ")),
            ("B", "Bold", () => Wrap("**")),
            ("I", "Italic", () => Wrap("_")),
            ("S", "Strikethrough", () => Wrap("~~")),
        ];
        foreach (var (label, name, apply) in tools)
        {
            var b = new Button
            {
                Content = label,
                Style = (Style)Resources["IconButton"],
                FontFamily = FontFamily,
                FontSize = 11.5,
                FontWeight = label == "B" ? FontWeights.Bold : FontWeights.SemiBold,
                FontStyle = label == "I" ? FontStyles.Italic : FontStyles.Normal,
                Width = 26,
                Height = 24,
                ToolTip = name,
            };
            if (label == "S")
            {
                b.Content = new TextBlock { Text = "S", TextDecorations = TextDecorations.Strikethrough };
            }
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) =>
            {
                if (_editing is null)
                {
                    return;
                }
                var e = apply();
                NoteEditor.Text = e.Text; // Raises NoteEdited, which saves.
                NoteEditor.Focus();
                NoteEditor.Select(e.Start, e.Length);
            };
            NoteTools.Children.Add(b);
        }
        NotePinButton.Click += (_, _) =>
        {
            if (_editing is not null)
            {
                NotePinToggled?.Invoke(_editing);
            }
        };
        NoteCopyButton.Click += (_, _) =>
        {
            if (_editing is { Text.Length: > 0 } n)
            {
                try
                {
                    Clipboard.SetText(n.Text);
                    NoteHint.Text = "Copied";
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    NoteHint.Text = "Couldn't copy: the clipboard is busy";
                }
            }
        };
        NoteEditor.TextChanged += (_, _) =>
        {
            UpdateNoteFooter();
            UpdateNoteTasks();
        };
        NoteSnoozeButton.Click += (_, _) =>
        {
            if (_editing is not null && _reminderLine is { } line)
            {
                NoteReminderSnoozed?.Invoke(_editing, line);
            }
            HideNoteReminder();
        };
        NoteDoneButton.Click += (_, _) =>
        {
            if (_editing is not null && _reminderLine is { } line && !_reminderRepeats)
            {
                NoteEditor.Text = NoteReminder.MarkDone(NoteEditor.Text, line); // Raises NoteEdited, which saves.
            }
            HideNoteReminder(); // A repeating one is just put away: it comes back on its next day.
        };
        NoteEditor.SelectionChanged += (_, _) => UpdateNoteFooter();
        NoteEditor.PreviewKeyDown += (_, e) =>
        {
            // Ctrl+Enter ticks the checklist item the caret is on (or makes the line one).
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && _editing is not null)
            {
                ToggleTask(NoteFormat.LineAt(NoteEditor.Text, NoteEditor.CaretIndex));
                e.Handled = true;
            }
        };
    }

    /// <summary>
    /// Shows the reminder on <paramref name="line"/> of the note in the editor above its text, with Snooze and Done.
    /// It goes when either is clicked or another note is opened.
    /// </summary>
    public void ShowNoteReminder(string line, NoteReminder reminder)
    {
        _reminderLine = line;
        _reminderRepeats = reminder.Repeats;
        NoteReminderText.Text = reminder.Text;
        NoteReminderBar.ToolTip = line;
        NoteDoneButton.ToolTip = reminder.Repeats ? "Put it away until its next day. Tick or delete the line to stop it repeating." : "Tick the line: it won't remind you again";
        NoteSnoozeButton.ToolTip = $"Remind me again at {DateTime.Now.Add(NoteReminder.SnoozeTime).ToString("t", CultureInfo.CurrentCulture)}";
        NoteReminderBar.Visibility = Visibility.Visible;
    }

    void HideNoteReminder()
    {
        _reminderLine = null;
        NoteReminderBar.Visibility = Visibility.Collapsed;
    }

    void ToggleTask(int line)
    {
        int caret = NoteEditor.CaretIndex;
        string text = NoteFormat.ToggleTask(NoteEditor.Text, line);
        int shift = text.Length - NoteEditor.Text.Length; // "[ ] " added to a plain line.
        NoteEditor.Text = text; // Raises NoteEdited, which saves.
        NoteEditor.CaretIndex = Math.Clamp(caret + (NoteFormat.LineAt(text, caret) >= line ? shift : 0), 0, text.Length);
    }

    void UpdateNoteTasks()
    {
        IReadOnlyList<(int Line, bool Done, string Text)> tasks = _editing is null ? [] : NoteFormat.Tasks(NoteEditor.Text);
        NoteTaskList.Children.Clear();
        foreach (var (line, done, label) in tasks.Take(40))
        {
            var text = new TextBlock
            {
                Text = label.Length > 0 ? label : "(empty)",
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 200,
                TextDecorations = done ? TextDecorations.Strikethrough : null,
                Opacity = done ? 0.6 : 1,
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush"); // Follows a theme change.
            var box = new CheckBox
            {
                IsChecked = done,
                Content = text,
                Margin = new Thickness(0, 0, 14, 4),
                Focusable = false,
            };
            AutomationProperties.SetName(box, label);
            box.Click += (_, _) => ToggleTask(line);
            NoteTaskList.Children.Add(box);
        }
        NoteTasksHost.Visibility = tasks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    NoteFormat.Edit Line(string prefix) => NoteFormat.ToggleLinePrefix(NoteEditor.Text, NoteEditor.SelectionStart, NoteEditor.SelectionLength, prefix);

    NoteFormat.Edit Wrap(string mark) => NoteFormat.Wrap(NoteEditor.Text, NoteEditor.SelectionStart, NoteEditor.SelectionLength, mark);

    /// <summary>When the "remind …" line under the caret is next due, as IslandX scheduled it, and whether it repeats.</summary>
    (DateTime At, bool Repeats)? CaretReminder()
    {
        var lines = NoteEditor.Text.Split('\n');
        int i = NoteFormat.LineAt(NoteEditor.Text, NoteEditor.CaretIndex);
        string line = i < lines.Length ? lines[i].Trim() : "";
        if (NoteReminder.Parse(line, DateTime.Now) is not { } parsed)
        {
            return null;
        }
        return (_editing?.Reminders.FirstOrDefault(r => r.Line == line) is { } known ? known.At : parsed.At, parsed.Repeats);
    }

    static string When(DateTime at)
    {
        var today = DateTime.Today;
        string day = at.Date == today ? "today" : at.Date == today.AddDays(1) ? "tomorrow"
            : at.ToString(at.Year == today.Year ? "ddd d MMM" : "ddd d MMM yyyy", CultureInfo.CurrentCulture);
        return $"{day} at {at.ToString("t", CultureInfo.CurrentCulture)}";
    }

    /// <summary>Says something below the note, until the next change.</summary>
    public void ShowNoteHint(string text) => NoteHint.Text = text;

    void UpdateNoteFooter()
    {
        int words = NoteFormat.Words(NoteEditor.Text);
        NoteHint.Text = _editing is null ? "" : $"{words} word{(words == 1 ? "" : "s")} · Edited {Ago(DateTimeOffset.Now - _editing.Updated)}";
        if (_editing is not null && CaretReminder() is { } reminder)
        {
            NoteHint.Text = $"Reminder {When(reminder.At)}{(reminder.Repeats ? ", then repeats" : "")} · Ctrl+Enter ticks a checklist line";
        }
        NotePinButton.Content = _editing?.Pinned == true ? "" : "";
        NotePinButton.ToolTip = _editing?.Pinned == true ? "Unpin" : "Pin to the top";
        NotePinButton.IsEnabled = NoteCopyButton.IsEnabled = _editing is not null;
        foreach (UIElement b in NoteTools.Children)
        {
            b.IsEnabled = _editing is not null;
        }
    }
}
