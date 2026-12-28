using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>
/// A reminder without typing its "remind" line: a day, a time, how often and what about. It makes the same line
/// people type (<see cref="NoteReminder.Line"/>), so it shows, snoozes and repeats like any other.
/// </summary>
sealed class ReminderForm : UserControl
{
    readonly Ui _ui;
    readonly TextBox _text, _time;
    readonly TextBlock _month, _summary;
    readonly UniformGrid _days = new() { Columns = 7 };
    readonly Border _calendar;
    readonly Button _add;
    readonly Dictionary<ReminderRepeat, Button> _repeats = [];
    DateOnly _shown, _day;
    ReminderRepeat _repeat;

    public event Action<string>? Added;
    public event Action? Cancelled;

    public ReminderForm(Ui ui)
    {
        _ui = ui;
        var soon = DateTime.Now.AddHours(1);
        _day = DateOnly.FromDateTime(soon);
        _shown = new DateOnly(_day.Year, _day.Month, 1);

        _month = ui.Label(13, ui.Text, FontWeight.SemiBold);
        _month.HorizontalAlignment = HorizontalAlignment.Center;
        var back = ui.IconButton(Icons.Back, "Previous month", () => ShowMonth(_shown.AddMonths(-1)), 26);
        var forward = ui.IconButton(Icons.Forward, "Next month", () => ShowMonth(_shown.AddMonths(1)), 26);
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(forward, Dock.Right);
        _calendar = ui.Card(new StackPanel { Spacing = 4, Children = { new DockPanel { Children = { back, forward, _month } }, _days } });
        _calendar.Padding = new Thickness(12);

        _text = ui.Input("What about", "What about?", ui.Tile);
        _text.MaxLength = 200;
        _time = ui.Input("Time", "9:30 am or 18:00", ui.Tile);
        _time.Text = soon.ToString("h tt", CultureInfo.InvariantCulture).ToLowerInvariant();
        _text.TextChanged += (_, _) => Summarize();
        _time.TextChanged += (_, _) => Summarize();
        var repeats = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var r in Enum.GetValues<ReminderRepeat>())
        {
            repeats.Children.Add(_repeats[r] = ui.TextButton(r.ToString(), () => Pick(r), small: true));
        }
        _summary = ui.Label(12, ui.Secondary);
        _summary.TextWrapping = TextWrapping.WrapWithOverflow;
        _summary.Height = 34;
        _add = ui.TextButton("Add reminder", Add, filled: true);
        var fields = ui.Card(new StackPanel
        {
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                _text, _time, repeats, _summary,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _add, ui.TextButton("Cancel", () => Cancelled?.Invoke()) } },
            },
        });
        Grid.SetColumn(fields, 2);
        Content = new Grid { ColumnDefinitions = new("240,12,*"), Children = { _calendar, fields } };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is TextBox)
            {
                Add();
                e.Handled = true;
            }
        };
        AttachedToVisualTree += (_, _) => Ui.FocusSoon(_text);
        ShowMonth(_shown);
        Pick(ReminderRepeat.Once);
    }

    void ShowMonth(DateOnly month)
    {
        _shown = month;
        _month.Text = month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var (from, days) = CalendarGrid.Range(CalendarView.Month, month, format.FirstDayOfWeek);
        _days.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var name = _ui.Label(10, _ui.Secondary);
            name.Text = format.ShortestDayNames[((int)format.FirstDayOfWeek + i) % 7];
            name.HorizontalAlignment = HorizontalAlignment.Center;
            _days.Children.Add(name);
        }
        for (int i = 0; i < days; i++)
        {
            var day = from.AddDays(i);
            var b = _ui.TextButton(day.Day.ToString(CultureInfo.CurrentCulture), () =>
            {
                _day = day;
                ShowMonth(new DateOnly(day.Year, day.Month, 1));
            }, filled: day == _day, small: true);
            b.Height = 25;
            b.Padding = default;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.IsEnabled = day >= today;
            b.Opacity = day < today ? 0.3 : day.Month == month.Month ? 1 : 0.55;
            if (day != _day)
            {
                b.Background = Brushes.Transparent;
                b.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
            }
            AutomationProperties.SetName(b, day.ToString("D", CultureInfo.CurrentCulture) + (day == _day ? ", selected" : ""));
            _days.Children.Add(b);
        }
        Summarize();
    }

    void Pick(ReminderRepeat repeat)
    {
        _repeat = repeat;
        foreach (var (r, b) in _repeats)
        {
            _ui.Mark(b, r == repeat);
        }
        // Daily and weekdays start at the next one: no day to pick.
        _calendar.IsEnabled = repeat is ReminderRepeat.Once or ReminderRepeat.Weekly;
        _calendar.Opacity = _calendar.IsEnabled ? 1 : 0.4;
        Summarize();
    }

    /// <summary>The "remind" line as the form stands (null when it can't be added yet), and what to say about it.</summary>
    (string? Line, string Message) Read()
    {
        if (!NoteReminder.TryParseTime(_time.Text, out var time))
        {
            return (null, "Type a time, such as 9:30 am or 18:00.");
        }
        var now = DateTime.Now;
        var at = _day.ToDateTime(TimeOnly.FromTimeSpan(time));
        if (_repeat == ReminderRepeat.Once && at <= now)
        {
            return (null, "That time has passed. Pick a later time or day.");
        }
        string line = NoteReminder.Line(at, _text.Text ?? "", _repeat);
        string how = _repeat switch
        {
            ReminderRepeat.Daily => "Every day, first ",
            ReminderRepeat.Weekdays => "Monday to Friday, first ",
            ReminderRepeat.Weekly => $"Every {at.ToString("dddd", CultureInfo.CurrentCulture)}, first ",
            _ => "Reminds you ",
        };
        return (line, how + NotesPage.When(NoteReminder.Parse(line, now)?.At ?? at) + ".");
    }

    void Summarize()
    {
        var (line, message) = Read();
        _summary.Text = message;
        _add.IsEnabled = line is not null;
        _add.Opacity = line is null ? 0.4 : 1;
    }

    void Add()
    {
        if (Read().Line is { } line)
        {
            Added?.Invoke(line);
        }
    }
}
