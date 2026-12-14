using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// The New reminder form on the Notes page: a date from a month calendar, a time, how often, and what about.
/// It makes the same "remind …" line people type in notes (<see cref="NoteReminder.Line"/>), so the reminder
/// shows, snoozes, repeats and is done like any other.
/// </summary>
public partial class DashboardView
{
    /// <summary>A reminder was made: its "remind …" line, for the Reminders note.</summary>
    public event Action<string>? ReminderAdded;

    DateOnly _reminderMonth, _reminderDate;
    ReminderRepeat _reminderRepeat;

    void InitReminderForm()
    {
        ReminderNewButton.Click += (_, _) => OpenReminderForm();
        ReminderCancel.Click += (_, _) => CloseReminderForm();
        ReminderPrevMonth.Click += (_, _) => ShowReminderMonth(_reminderMonth.AddMonths(-1));
        ReminderNextMonth.Click += (_, _) => ShowReminderMonth(_reminderMonth.AddMonths(1));
        ReminderAdd.Click += (_, _) => AddReminder();
        ReminderText.TextChanged += (_, _) => UpdateReminderSummary();
        ReminderTime.TextChanged += (_, _) => UpdateReminderSummary();
        ReminderForm.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.OriginalSource is TextBox)
            {
                AddReminder();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseReminderForm();
                e.Handled = true;
            }
        };

        var names = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames;
        for (int i = 0; i < 7; i++)
        {
            ReminderWeekdays.Children.Add(new TextBlock
            {
                Text = names[((int)FirstDay + i) % 7], Style = (Style)Resources["Small"], FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2),
            });
        }
        foreach (var (label, hour) in new[] { ("9 am", 9), ("1 pm", 13), ("6 pm", 18) })
        {
            var chip = new Button
            {
                Style = (Style)Resources["PillButton"], Content = label, Height = 24, FontSize = 11,
                Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 4, 0),
            };
            AutomationProperties.SetName(chip, $"Time {label}");
            chip.Click += (_, _) => ReminderTime.Text = TimeText(new TimeSpan(hour, 0, 0));
            ReminderTimeChips.Children.Add(chip);
        }
    }

    /// <summary>Opens the form in place of the note editor: today, at the next full hour, once.</summary>
    public void OpenReminderForm()
    {
        var now = DateTime.Now;
        var at = now.Date.AddHours(now.Hour + 1);
        _reminderDate = DateOnly.FromDateTime(at);
        _reminderRepeat = ReminderRepeat.Once;
        ReminderText.Text = "";
        ReminderTime.Text = TimeText(at.TimeOfDay);
        NoteEditorPanel.Visibility = Visibility.Collapsed;
        ReminderForm.Visibility = Visibility.Visible;
        ShowReminderMonth(new DateOnly(_reminderDate.Year, _reminderDate.Month, 1));
        ShowReminderRepeats();
        // After layout: the form was collapsed a moment ago and can't take focus yet.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => Keyboard.Focus(ReminderText));
    }

    void CloseReminderForm()
    {
        ReminderForm.Visibility = Visibility.Collapsed;
        NoteEditorPanel.Visibility = Visibility.Visible;
    }

    void ShowReminderMonth(DateOnly month)
    {
        _reminderMonth = month;
        ReminderMonth.Text = month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        var today = DateOnly.FromDateTime(DateTime.Today);
        ReminderPrevMonth.IsEnabled = month > new DateOnly(today.Year, today.Month, 1); // Nothing to pick in a month gone by.
        ReminderDays.Children.Clear();
        var (from, days) = CalendarGrid.Range(CalendarView.Month, month, FirstDay);
        for (int i = 0; i < days; i++)
        {
            var day = from.AddDays(i);
            bool selected = day == _reminderDate, past = day < today, inMonth = day.Month == month.Month;
            var b = new Button
            {
                Style = (Style)Resources["PillButton"], Content = day.Day.ToString(CultureInfo.CurrentCulture),
                Height = 24, FontSize = 11, Padding = new Thickness(0), Margin = new Thickness(1),
                FontWeight = day == today ? FontWeights.Bold : FontWeights.Normal,
                Background = selected ? _text : System.Windows.Media.Brushes.Transparent,
                Foreground = selected ? _back : _text,
                IsEnabled = !past,
                Opacity = past ? 0.3 : inMonth ? 1 : 0.55,
            };
            string spoken = day.ToString("D", CultureInfo.CurrentCulture);
            AutomationProperties.SetName(b, selected ? $"{spoken}, selected" : spoken);
            b.Click += (_, _) =>
            {
                _reminderDate = day;
                ShowReminderMonth(new DateOnly(day.Year, day.Month, 1));
            };
            ReminderDays.Children.Add(b);
        }
        UpdateReminderSummary();
    }

    void ShowReminderRepeats()
    {
        ReminderRepeats.Children.Clear();
        foreach (var (repeat, label) in new[]
        {
            (ReminderRepeat.Once, "Once"), (ReminderRepeat.Daily, "Daily"),
            (ReminderRepeat.Weekdays, "Weekdays"), (ReminderRepeat.Weekly, "Weekly"),
        })
        {
            var chip = Chip(label, repeat == _reminderRepeat, true);
            chip.Height = 24;
            chip.Padding = new Thickness(9, 0, 9, 0);
            chip.ToolTip = repeat switch
            {
                ReminderRepeat.Daily => "Every day at this time",
                ReminderRepeat.Weekdays => "Monday to Friday at this time",
                ReminderRepeat.Weekly => "Every week on the day you pick",
                _ => "Once, on the day you pick",
            };
            chip.Click += (_, _) =>
            {
                _reminderRepeat = repeat;
                ShowReminderRepeats();
            };
            ReminderRepeats.Children.Add(chip);
        }
        // Every day and weekdays don't need a date: they start at the next one.
        bool needsDate = _reminderRepeat is ReminderRepeat.Once or ReminderRepeat.Weekly;
        ReminderCalendar.IsEnabled = needsDate;
        ReminderCalendar.Opacity = needsDate ? 1 : 0.4;
        UpdateReminderSummary();
    }

    /// <summary>The reminder's line as the form stands, or why it can't be added yet.</summary>
    (string? Line, string Message) ReminderFromForm()
    {
        if (!NoteReminder.TryParseTime(ReminderTime.Text, out var time))
        {
            return (null, "Type a time, such as 9:30 am or 18:00.");
        }
        var now = DateTime.Now;
        var at = _reminderDate.ToDateTime(TimeOnly.FromTimeSpan(time));
        if (_reminderRepeat == ReminderRepeat.Once && at <= now)
        {
            return (null, "That time has passed. Pick a later time or day.");
        }
        string line = NoteReminder.Line(at, ReminderText.Text, _reminderRepeat);
        if (NoteReminder.Parse(line, now) is not { } next)
        {
            return (null, "IslandX can't keep that reminder."); // Not expected: Line always reads back.
        }
        string how = _reminderRepeat switch
        {
            ReminderRepeat.Daily => "Every day. First ",
            ReminderRepeat.Weekdays => "Monday to Friday. First ",
            ReminderRepeat.Weekly => $"Every {at.ToString("dddd", CultureInfo.CurrentCulture)}. First ",
            _ => "",
        };
        string first = When(next.At);
        string where = Services.AppPackage.IsPackaged ? "on the island and as a Windows notification" : "on the island";
        return (line, $"{how}{(how.Length > 0 ? first : char.ToUpper(first[0], CultureInfo.CurrentCulture) + first[1..])}, {where}.");
    }

    /// <summary>A time for the time box, in the PC's 12- or 24-hour style, in words <see cref="NoteReminder.TryParseTime"/> reads.</summary>
    static string TimeText(TimeSpan time)
    {
        if (CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H'))
        {
            return $"{time.Hours}:{time.Minutes:00}";
        }
        int h12 = time.Hours % 12 == 0 ? 12 : time.Hours % 12;
        return $"{h12}:{time.Minutes:00} {(time.Hours < 12 ? "am" : "pm")}";
    }

    void UpdateReminderSummary()
    {
        if (ReminderForm.Visibility != Visibility.Visible)
        {
            return;
        }
        var (line, message) = ReminderFromForm();
        ReminderSummary.Text = message;
        ReminderAdd.IsEnabled = line is not null;
        ReminderAdd.Opacity = line is null ? 0.45 : 1;
    }

    void AddReminder()
    {
        if (ReminderFromForm().Line is { } line)
        {
            CloseReminderForm();
            ReminderAdded?.Invoke(line);
        }
    }
}
