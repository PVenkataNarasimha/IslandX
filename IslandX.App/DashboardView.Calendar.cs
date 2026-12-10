using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The Calendar page: Day, Week and Month views of Windows' calendar, and one event's details.</summary>
public partial class DashboardView
{
    public event Action? CalendarTurnOn;

    /// <summary>The view or its dates changed: the window reads <see cref="CalendarRange"/> again.</summary>
    public event Action? CalendarRangeChanged;

    /// <summary>A Join button: open this online meeting link.</summary>
    public event Action<Uri>? MeetingJoinRequested;

    CalendarView _calView = CalendarView.Day;
    DateOnly _calAnchor = DateOnly.FromDateTime(DateTime.Today);
    CalendarEvent? _calDetail;
    Brush _accent = Brushes.DodgerBlue;
    (IReadOnlyList<CalendarEvent>? Events, string? Message, bool CanTurnOn, DateTimeOffset Now) _calLast;

    static DayOfWeek FirstDay => CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    /// <summary>The days the current view shows.</summary>
    public (DateOnly From, int Days) CalendarRange => CalendarGrid.Range(_calView, _calAnchor, FirstDay);

    void InitCalendar()
    {
        CalendarOnButton.Click += (_, _) => CalendarTurnOn?.Invoke();
        CalDayButton.Click += (_, _) => SetCalendarView(CalendarView.Day, _calAnchor);
        CalWeekButton.Click += (_, _) => SetCalendarView(CalendarView.Week, _calAnchor);
        CalMonthButton.Click += (_, _) => SetCalendarView(CalendarView.Month, _calAnchor);
        CalPrevButton.Click += (_, _) => SetCalendarView(_calView, CalendarGrid.Step(_calView, _calAnchor, -1));
        CalNextButton.Click += (_, _) => SetCalendarView(_calView, CalendarGrid.Step(_calView, _calAnchor, 1));
        CalTodayButton.Click += (_, _) => SetCalendarView(_calView, DateOnly.FromDateTime(DateTime.Today));
        CalBackButton.Click += (_, _) =>
        {
            _calDetail = null;
            RenderCalendar();
        };
    }

    void SetCalendarView(CalendarView view, DateOnly anchor)
    {
        (_calView, _calAnchor, _calDetail) = (view, anchor, null);
        RenderCalendar();
        CalendarRangeChanged?.Invoke();
    }

    /// <summary>
    /// <paramref name="events"/> covers <see cref="CalendarRange"/>, or is null with a message:
    /// off, loading or refused. <paramref name="canTurnOn"/> shows the Turn on button.
    /// </summary>
    public void SetCalendar(IReadOnlyList<CalendarEvent>? events, string? message, bool canTurnOn, DateTimeOffset now)
    {
        _calLast = (events, message, canTurnOn, now);
        RenderCalendar();
    }

    void RenderCalendar()
    {
        var (events, message, canTurnOn, now) = _calLast;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var (from, days) = CalendarRange;
        CalTitle.Text = _calView switch
        {
            CalendarView.Day => _calAnchor == today ? $"Today, {_calAnchor:d MMMM}" : _calAnchor.ToString("dddd d MMMM"),
            CalendarView.Week => $"{from:d MMM} – {from.AddDays(6):d MMM yyyy}",
            _ => _calAnchor.ToString("MMMM yyyy"),
        };
        foreach (var (button, view) in new[] { (CalDayButton, CalendarView.Day), (CalWeekButton, CalendarView.Week), (CalMonthButton, CalendarView.Month) })
        {
            button.Background = view == _calView ? _text : _hover;
            button.Foreground = view == _calView ? _back : _text;
        }

        CalendarOff.Visibility = Vis(events is null);
        CalendarMessage.Text = message ?? "";
        CalendarOnButton.Visibility = Vis(canTurnOn);
        CalDetails.Visibility = Vis(events is not null && _calDetail is not null);
        CalScroll.Visibility = Vis(events is not null && _calDetail is null && _calView == CalendarView.Day);
        CalGrid.Visibility = Vis(events is not null && _calDetail is null && _calView != CalendarView.Day);
        CalendarList.Children.Clear();
        CalGrid.Children.Clear();
        CalGrid.RowDefinitions.Clear();
        CalGrid.ColumnDefinitions.Clear();
        if (events is null)
        {
            return;
        }
        if (_calDetail is not null)
        {
            RenderDetails(_calDetail);
        }
        switch (_calView)
        {
            case CalendarView.Day:
                RenderDay(events, now);
                break;
            case CalendarView.Week:
                RenderWeek(events, from, today);
                break;
            default:
                RenderMonth(events, from, today);
                break;
        }
    }

    void RenderDay(IReadOnlyList<CalendarEvent> events, DateTimeOffset now)
    {
        var onDay = events.Where(e => e.IsOn(_calAnchor)).ToList();
        if (onDay.Count == 0)
        {
            CalendarList.Children.Add(new TextBlock { Style = (Style)Resources["Small"], Text = "Nothing on your calendar this day." });
            return;
        }
        bool today = _calAnchor == DateOnly.FromDateTime(now.LocalDateTime);
        foreach (var e in onDay)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var when = new TextBlock
            {
                Text = today ? e.When(now) : e.AllDay ? "All day" : e.Start.LocalDateTime.ToString("t"),
                Width = 70, FontSize = 12, Foreground = _text, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(when, Dock.Left);
            if (now < e.End && JoinButton(e, 24) is { } join)
            {
                join.Margin = new Thickness(6, 0, 0, 0);
                DockPanel.SetDock(join, Dock.Right);
                row.Children.Add(join);
            }
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = e.Subject, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = _text, TextTrimming = TextTrimming.CharacterEllipsis });
            string sub = string.Join(" · ", new[] { e.Location, e.Calendar }.Where(s => s.Length > 0));
            if (sub.Length > 0)
            {
                text.Children.Add(new TextBlock { Text = sub, Style = (Style)Resources["Small"], TextTrimming = TextTrimming.CharacterEllipsis });
            }
            row.Children.Add(when);
            row.Children.Add(text);
            OnClick(row, () => ShowDetails(e));
            CalendarList.Children.Add(row);
        }
    }

    void RenderWeek(IReadOnlyList<CalendarEvent> events, DateOnly from, DateOnly today)
    {
        for (int i = 0; i < 7; i++)
        {
            CalGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var day = from.AddDays(i);
            var column = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0), Background = Brushes.Transparent };
            var header = new TextBlock
            {
                Text = day.ToString("ddd d"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand,
                FontWeight = day == today ? FontWeights.Bold : FontWeights.SemiBold, Foreground = day == today ? _accent : _secondary,
            };
            OnClick(header, () => SetCalendarView(CalendarView.Day, day));
            column.Children.Add(header);
            var onDay = events.Where(e => e.IsOn(day)).ToList();
            foreach (var e in onDay.Take(6))
            {
                var chip = new Border { Background = _hover, CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 2, 5, 3), Margin = new Thickness(0, 0, 0, 3), Cursor = Cursors.Hand };
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = e.AllDay ? "All day" : e.Start.LocalDateTime.ToString("t"), FontSize = 10.5, Foreground = _secondary });
                text.Children.Add(new TextBlock { Text = e.Subject, FontSize = 11.5, Foreground = _text, TextTrimming = TextTrimming.CharacterEllipsis });
                chip.Child = text;
                OnClick(chip, () => ShowDetails(e));
                column.Children.Add(chip);
            }
            if (onDay.Count > 6)
            {
                var more = new TextBlock { Text = $"+{onDay.Count - 6} more", FontSize = 11, Foreground = _secondary, Cursor = Cursors.Hand };
                OnClick(more, () => SetCalendarView(CalendarView.Day, day));
                column.Children.Add(more);
            }
            Grid.SetColumn(column, i);
            CalGrid.Children.Add(column);
        }
    }

    void RenderMonth(IReadOnlyList<CalendarEvent> events, DateOnly from, DateOnly today)
    {
        for (int c = 0; c < 7; c++)
        {
            CalGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var name = new TextBlock { Text = from.AddDays(c).ToString("ddd"), FontSize = 11, Foreground = _secondary, HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(name, c);
            CalGrid.Children.Add(name);
        }
        CalGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Only the weeks this month touches: 5 most months, 4 or 6 at times.
        int weeks = (int)Math.Ceiling((new DateOnly(_calAnchor.Year, _calAnchor.Month, 1).DayNumber - from.DayNumber + DateTime.DaysInMonth(_calAnchor.Year, _calAnchor.Month)) / 7.0);
        for (int r = 0; r < weeks; r++)
        {
            CalGrid.RowDefinitions.Add(new RowDefinition());
        }
        for (int i = 0; i < weeks * 7; i++)
        {
            var day = from.AddDays(i);
            int count = events.Count(e => e.IsOn(day));
            var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var number = new Border
            {
                Width = 19, Height = 19, CornerRadius = new CornerRadius(9.5),
                Background = day == today ? _accent : Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = day.Day.ToString(CultureInfo.CurrentCulture), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = day == today ? _back : _text, Opacity = day.Month == _calAnchor.Month ? 1 : 0.4,
                    FontWeight = day == today ? FontWeights.Bold : FontWeights.Normal,
                },
            };
            cell.Children.Add(number);
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 4, Margin = new Thickness(0, 1, 0, 0) };
            for (int d = 0; d < Math.Min(count, 3); d++)
            {
                dots.Children.Add(new System.Windows.Shapes.Ellipse { Width = 4, Height = 4, Margin = new Thickness(1, 0, 1, 0), Fill = _accent });
            }
            cell.Children.Add(dots);
            var hit = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = cell, ToolTip = count > 0 ? $"{count} event{(count == 1 ? "" : "s")}" : null };
            OnClick(hit, () => SetCalendarView(CalendarView.Day, day));
            Grid.SetRow(hit, 1 + i / 7);
            Grid.SetColumn(hit, i % 7);
            CalGrid.Children.Add(hit);
        }
    }

    void ShowDetails(CalendarEvent e)
    {
        _calDetail = e;
        RenderCalendar();
    }

    /// <summary>Opens the Calendar page on one event (from the island's meeting countdown).</summary>
    public void ShowEvent(CalendarEvent e)
    {
        (_calView, _calAnchor, _calDetail) = (CalendarView.Day, DateOnly.FromDateTime(e.Start.LocalDateTime), e);
        ShowPage(DashPage.Calendar);
        RenderCalendar();
        CalendarRangeChanged?.Invoke();
    }

    /// <summary>"Join Teams" for an event with an online meeting link; null when it has none.</summary>
    Button? JoinButton(CalendarEvent e, double height)
    {
        if (MeetingLink.Find(e) is not { } link)
        {
            return null;
        }
        var button = new Button
        {
            Style = (Style)Resources["PillButton"], Height = height, Padding = new Thickness(10, 0, 10, 0), FontSize = 11.5,
            Content = $"Join {link.Service}", ToolTip = link.Uri.Host, VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, args) =>
        {
            args.Handled = true;
            MeetingJoinRequested?.Invoke(link.Uri);
        };
        return button;
    }

    void RenderDetails(CalendarEvent e)
    {
        var p = CalDetailsPanel;
        p.Children.Clear();
        p.Children.Add(new TextBlock { Text = e.Subject, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = _text, TextWrapping = TextWrapping.Wrap });
        p.Children.Add(new TextBlock { Text = $"{e.Start.LocalDateTime:dddd d MMMM} · {e.Range()}", FontSize = 12.5, Foreground = _text, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (JoinButton(e, 28) is { } join)
        {
            join.HorizontalAlignment = HorizontalAlignment.Left;
            join.Margin = new Thickness(0, 8, 0, 2);
            p.Children.Add(join);
        }
        foreach (var (glyph, value) in new[] { ("", e.Location), ("", e.Calendar) })
        {
            if (value.Length == 0)
            {
                continue;
            }
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            line.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = _secondary, Margin = new Thickness(0, 2, 6, 0) });
            line.Children.Add(new TextBlock { Text = value, Style = (Style)Resources["Small"], TextWrapping = TextWrapping.Wrap, MaxWidth = 500 });
            p.Children.Add(line);
        }
        if (e.Details.Length > 0)
        {
            p.Children.Add(new TextBlock { Text = e.Details, FontSize = 12, Foreground = _secondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        }
    }

    static void OnClick(FrameworkElement element, Action action) =>
        element.MouseLeftButtonUp += (_, args) =>
        {
            args.Handled = true;
            action();
        };
}
