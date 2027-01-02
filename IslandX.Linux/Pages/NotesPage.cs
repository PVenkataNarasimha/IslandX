using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>
/// The Notes page: the list, and the open note as plain text. Its "[ ]" lines are checkboxes above the text too,
/// and a "remind" line says when it is due.
/// </summary>
sealed class NotesPage : UserControl
{
    /// <summary>The first line of the note that the New reminder form adds its reminders to.</summary>
    const string RemindersTitle = "# Reminders";

    readonly Ui _ui;
    readonly NotesStore _notes;
    readonly StackPanel _list = new() { Spacing = 4 };
    readonly WrapPanel _tasks = new();
    readonly ScrollViewer _tasksHost;
    readonly TextBox _editor;
    readonly Button _delete;
    readonly TextBlock _hint, _reminderText;
    readonly Border _reminderBar;
    readonly Grid _page;
    Note? _note;
    string? _reminderLine;
    bool _loading, _armed;

    public NotesPage(Ui ui, NotesStore notes)
    {
        (_ui, _notes) = (ui, notes);
        _editor = ui.Input("Note", "Write something. A line like \"remind 3pm call Ravi\" reminds you.");
        _editor.AcceptsReturn = true;
        _editor.TextWrapping = TextWrapping.Wrap;
        _editor.MaxLength = NotesFile.MaxLength;
        _editor.VerticalContentAlignment = VerticalAlignment.Top;
        _editor.TextChanged += (_, _) => Edited();
        _editor.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.CaretIndexProperty)
            {
                ShowHint();
            }
        };
        _editor.AddHandler(KeyDownEvent, (_, e) =>
        {
            // Ctrl+Enter ticks the checklist line the caret is on, or makes the line one.
            if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.Control })
            {
                ToggleTask(NoteFormat.LineAt(_editor.Text, _editor.CaretIndex));
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        _delete = ui.TextButton("Delete", DeleteNote, small: true);
        _delete.LostFocus += (_, _) => Arm(false);
        _hint = ui.Label(11, ui.Secondary);
        _hint.Margin = new Thickness(8, 0);
        DockPanel.SetDock(_delete, Dock.Right);
        var footer = new DockPanel { Height = 28, Children = { _delete, _hint } };

        _reminderText = ui.Label(13, ui.Text, FontWeight.SemiBold);
        _reminderText.Margin = new Thickness(10, 0);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                ui.TextButton("Snooze 10 min", () => EndReminder(snooze: true), small: true),
                ui.TextButton("Done", () => EndReminder(snooze: false), filled: true, small: true),
            },
        };
        DockPanel.SetDock(buttons, Dock.Right);
        _reminderBar = new Border { Background = ui.Tile, CornerRadius = new CornerRadius(14), Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 6), IsVisible = false };
        _reminderBar.Child = new DockPanel { Children = { buttons, _reminderText } };
        _tasksHost = new ScrollViewer { Content = _tasks, MaxHeight = 60, Margin = new Thickness(8, 0, 0, 4) };

        DockPanel.SetDock(_reminderBar, Dock.Top);
        DockPanel.SetDock(_tasksHost, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        var right = ui.Card(new DockPanel { Children = { _reminderBar, _tasksHost, footer, _editor } });
        right.Padding = new Thickness(8);

        var add = ui.TextButton("New note", () => NewNote());
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        var remind = ui.IconButton(Icons.Bell, "New reminder", OpenForm, 32);
        remind.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(remind, Dock.Right);
        var top = new DockPanel { Children = { remind, add } };
        DockPanel.SetDock(top, Dock.Top);
        var left = ui.Card(new DockPanel { Children = { top, new ScrollViewer { Content = _list, Margin = new Thickness(0, 8, 0, 0) } } });
        left.Padding = new Thickness(10);
        Grid.SetColumn(right, 2);
        _page = new Grid { ColumnDefinitions = new("180,12,*"), Children = { left, right } };
        Content = _page;
        Open(notes.All.FirstOrDefault());
    }

    /// <summary>Ready to type, when the page is shown.</summary>
    public void Enter()
    {
        Arm(false);
        Ui.FocusSoon(_editor);
    }

    /// <summary>Opens the note with this reminder, with Snooze and Done above the text. Nothing when the line is gone.</summary>
    public void OpenReminder(string line)
    {
        if (_notes.All.FirstOrDefault(n => n.Reminders.Any(r => r.Line == line)) is not { } note || NoteReminder.Parse(line, DateTime.Now) is not { } reminder)
        {
            return;
        }
        Content = _page;
        Open(note);
        _reminderLine = line;
        _reminderText.Text = reminder.Text;
        _reminderBar.IsVisible = true;
    }

    void EndReminder(bool snooze)
    {
        if (_note is { } note && _reminderLine is { } line)
        {
            if (snooze)
            {
                _notes.Snooze(note, line);
            }
            else if (NoteReminder.Parse(line, DateTime.Now) is { Repeats: false }) // A repeating one is only put away: it comes back on its next day.
            {
                _editor.Text = NoteReminder.MarkDone(_editor.Text, line);
            }
        }
        _reminderLine = null;
        _reminderBar.IsVisible = false;
        ShowHint();
    }

    public void Open(Note? note)
    {
        _note = note;
        _list.Children.Clear();
        foreach (var n in _notes.All)
        {
            var b = _ui.TextButton(Title(n), () => Open(n));
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Background = n == note ? _ui.Hover : Brushes.Transparent;
            _list.Children.Add(b);
        }
        _loading = true;
        _editor.Text = note?.Text ?? "";
        _loading = false;
        _reminderLine = null;
        _reminderBar.IsVisible = false;
        _delete.IsVisible = note is not null;
        Arm(false);
        ShowTasks();
        ShowHint();
    }

    /// <summary>The phone changed the notes: the open one stays open, with the caret where it was.</summary>
    public void Refresh()
    {
        if (_note is not null && _notes.All.Contains(_note) && _note.Text == (_editor.Text ?? ""))
        {
            var (start, end, line, bar) = (_editor.SelectionStart, _editor.SelectionEnd, _reminderLine, _reminderBar.IsVisible);
            Open(_note);
            (_editor.SelectionStart, _editor.SelectionEnd, _reminderLine, _reminderBar.IsVisible) = (start, end, line, bar);
            return;
        }
        int caret = _editor.CaretIndex;
        Open(_note is not null && _notes.All.Contains(_note) ? _note : _notes.All.FirstOrDefault());
        _editor.CaretIndex = Math.Min(caret, _editor.Text?.Length ?? 0);
    }

    static string Title(Note n) => NoteSummary.Of(n.Text) is { Total: > 0 } s ? $"{s.Done}/{s.Total} {s.Title}" : NoteSummary.Of(n.Text).Title;

    /// <summary>Opens a new note, or the empty one already there, starting with <paramref name="text"/>. False when there are as many as there can be.</summary>
    public bool NewNote(string text = "")
    {
        bool added = false;
        if ((_note is { Text: "" } ? _note : _notes.Add()) is { } note)
        {
            if (text.Length > 0)
            {
                _notes.Edit(note, text);
            }
            Open(note);
            _editor.CaretIndex = text.Length;
            added = true;
        }
        else
        {
            _hint.Text = NotesFile.Full;
        }
        _editor.Focus(); // Also when the list is full.
        return added;
    }

    void Edited()
    {
        string text = _editor.Text ?? "";
        if (_loading || (_note is null && text.Length == 0) || _note?.Text == text)
        {
            return;
        }
        bool isNew = _note is null;
        _note ??= _notes.Add(); // Typed without pressing New note first.
        if (_note is null)
        {
            _hint.Text = NotesFile.Full;
            return;
        }
        _notes.Edit(_note, text);
        if (isNew)
        {
            int caret = _editor.CaretIndex;
            Open(_note);
            _editor.CaretIndex = caret;
            return;
        }
        if (_notes.All.IndexOf(_note) is var i and >= 0 && i < _list.Children.Count && _list.Children[i] is Button { Content: TextBlock title } b)
        {
            title.Text = Title(_note);
            AutomationProperties.SetName(b, title.Text);
        }
        ShowTasks();
        ShowHint();
    }

    // Checklist

    void ShowTasks()
    {
        var tasks = _note is null ? [] : NoteFormat.Tasks(_note.Text);
        _tasks.Children.Clear();
        foreach (var (line, done, text) in tasks.Take(40))
        {
            var label = _ui.Label(12, _ui.Text);
            label.Text = text.Length > 0 ? text : "(empty)";
            label.MaxWidth = 150;
            label.TextDecorations = done ? TextDecorations.Strikethrough : null;
            label.Opacity = done ? 0.6 : 1;
            var box = new CheckBox { IsChecked = done, Content = label, MinHeight = 28, Padding = new Thickness(6, 0, 14, 0), Focusable = false }; // The keyboard stays in the text.
            AutomationProperties.SetName(box, text);
            box.Click += (_, _) => ToggleTask(line);
            _tasks.Children.Add(box);
        }
        _tasksHost.IsVisible = tasks.Count > 0;
    }

    void ToggleTask(int line)
    {
        string before = _editor.Text ?? "";
        int caret = _editor.CaretIndex;
        string after = NoteFormat.ToggleTask(before, line);
        _editor.Text = after;
        // "[ ] " added to a plain line moves what comes after it.
        _editor.CaretIndex = Math.Clamp(caret + (NoteFormat.LineAt(before, caret) >= line ? after.Length - before.Length : 0), 0, after.Length);
    }

    // Reminders

    /// <summary>Below the text: when the "remind" line under the caret is due.</summary>
    void ShowHint()
    {
        string text = _editor.Text ?? "";
        string line = text.Split('\n').ElementAtOrDefault(NoteFormat.LineAt(text, _editor.CaretIndex))?.Trim() ?? "";
        if (_note is not null && NoteReminder.Parse(line, DateTime.Now) is { } r)
        {
            var known = _note.Reminders.FirstOrDefault(k => k.Line == line);
            _hint.Text = known is { Shown: true } ? "Reminder shown" : $"Reminder {When(known?.At ?? r.At)}{(r.Repeats ? ", then repeats" : "")}";
        }
        else
        {
            _hint.Text = _note is null && text.Length > 0 ? NotesFile.Full : ""; // Written, but there was no room for it.
        }
    }

    public static string When(DateTime at)
    {
        var today = DateTime.Today;
        string day = at.Date == today ? "today" : at.Date == today.AddDays(1) ? "tomorrow"
            : at.ToString(at.Year == today.Year ? "ddd d MMM" : "ddd d MMM yyyy", CultureInfo.CurrentCulture);
        return $"{day} at {at.ToString("t", CultureInfo.CurrentCulture)}";
    }

    void OpenForm()
    {
        var form = new ReminderForm(_ui);
        form.Cancelled += () => Content = _page;
        form.Added += line =>
        {
            Content = _page;
            AddReminder(line);
        };
        Content = form;
    }

    /// <summary>To the end of the Reminders note, made the first time, where it can be read, changed or deleted like any line. False when there is no room for that note.</summary>
    public bool AddReminder(string line)
    {
        if ((_notes.All.FirstOrDefault(n => n.Text.TrimStart().Split('\n')[0].Trim() == RemindersTitle && n.Text.Length + line.Length < NotesFile.MaxLength)
            ?? _notes.Add()) is not { } note)
        {
            _hint.Text = NotesFile.Full;
            return false;
        }
        _notes.Edit(note, note.Text.Length == 0 ? $"{RemindersTitle}\n{line}" : $"{note.Text.TrimEnd()}\n{line}");
        Open(note);
        _editor.CaretIndex = note.Text.Length;
        Ui.FocusSoon(_editor);
        return true;
    }

    // Delete asks once: the first press turns it into "Really delete?".

    void Arm(bool on)
    {
        _armed = on;
        ((TextBlock)_delete.Content!).Text = on ? "Really delete?" : "Delete";
    }

    void DeleteNote()
    {
        if (_note is null)
        {
            return;
        }
        if (!_armed && _note.Text.Length > 0)
        {
            Arm(true);
            return;
        }
        _notes.Remove(_note);
        Open(_notes.All.FirstOrDefault());
    }
}
