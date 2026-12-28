using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux.Pages;

/// <summary>The Calendar page: a month with a dot on days that have something, and the chosen day's events.</summary>
sealed class CalendarPage : UserControl
{
    readonly Ui _ui;
    readonly TextBlock _month, _day;
    readonly UniformGrid _days = new() { Columns = 7 };
    readonly StackPanel _list = new() { Spacing = 6 };
    readonly Grid _page;
    readonly Control _off;
    readonly DayOfWeek _first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
    DateOnly _anchor = DateOnly.FromDateTime(DateTime.Now), _chosen;
    IReadOnlyList<CalendarEvent>? _events;
    string? _problem;

    /// <summary>Another month is shown.</summary>
    public event Action? RangeChanged;

    public event Action<Uri>? Joined;

    public CalendarPage(Ui ui, Action turnOn)
    {
        _ui = ui;
        _month = ui.Label(14, ui.Text, FontWeight.SemiBold);
        _month.Margin = new Thickness(6, 0);
        var arrows = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children = { ui.IconButton(Icons.Back, "Earlier", () => Step(-1), 26), ui.TextButton("Today", Today, small: true), ui.IconButton(Icons.Forward, "Later", () => Step(1), 26) },
        };
        DockPanel.SetDock(arrows, Dock.Right);
        var header = new DockPanel { Height = 28, Children = { arrows, _month } };
        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 6, 0, 2) };
        for (int i = 0; i < 7; i++)
        {
            var name = ui.Label(11, ui.Secondary);
            name.Text = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames[((int)_first + i) % 7];
            name.HorizontalAlignment = HorizontalAlignment.Center;
            names.Children.Add(name);
        }
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(names, Dock.Top);
        var month = ui.Card(new DockPanel { Children = { header, names, _days } });
        month.Padding = new Thickness(10);

        _day = ui.Label(14, ui.Text, FontWeight.SemiBold);
        _day.Margin = new Thickness(2, 4, 2, 8);
        DockPanel.SetDock(_day, Dock.Top);
        var day = ui.Card(new DockPanel { Children = { _day, new ScrollViewer { Content = _list } } });
        day.Padding = new Thickness(12, 10);
        Grid.SetColumn(day, 2);
        _page = new Grid { ColumnDefinitions = new("290,12,*"), Children = { month, day } };
        _off = ui.Off($"Calendar is off. When it is on, IslandX reads the calendars in {Os.Name}'s own Calendar app, also those of accounts you added in {Os.Name}'s settings. Nothing is changed or sent.", "Turn on", turnOn);
        Today();
    }

    /// <summary>The first day and how many: whole weeks around the month.</summary>
    public (DateOnly From, int Days) Range => CalendarGrid.Range(CalendarView.Month, _anchor, _first);

    void Today()
    {
        _chosen = DateOnly.FromDateTime(DateTime.Now);
        Go(_chosen);
    }

    void Step(int direction)
    {
        _chosen = CalendarGrid.Step(CalendarView.Month, _anchor, direction);
        Go(_chosen);
    }

    void Go(DateOnly day)
    {
        var before = Range;
        _anchor = day;
        if (Range != before)
        {
            _events = null;
            RangeChanged?.Invoke();
        }
        Draw();
    }

    /// <param name="events">Null while they are read, or when they can't be (<paramref name="problem"/>).</param>
    public void Show(bool on, IReadOnlyList<CalendarEvent>? events, string? problem)
    {
        (_events, _problem) = (events, problem);
        Content = on ? _page : _off;
        Draw();
    }

    void Draw()
    {
        _month.Text = _anchor.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var (from, count) = Range;
        bool keyboard = _days.IsKeyboardFocusWithin;
        _days.Children.Clear();
        for (int i = 0; i < count; i++)
        {
            var day = from.AddDays(i);
            bool busy = _events?.Any(e => e.IsOn(day)) == true, chosen = day == _chosen;
            var number = _ui.Label(12, chosen ? _ui.Back : day == today ? _ui.Accent : _ui.Text, day == today ? FontWeight.Bold : FontWeight.Normal);
            number.Text = day.Day.ToString(CultureInfo.CurrentCulture);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            var dot = new Ellipse { Width = 4, Height = 4, Fill = chosen ? _ui.Back : _ui.Accent, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2), IsVisible = busy };
            var b = _ui.Plain(new Panel { Children = { number, dot } }, day.ToString("D", CultureInfo.CurrentCulture) + (busy ? ", has events" : ""), () => Choose(day));
            _ui.Fill(b, chosen);
            if (!chosen)
            {
                b.Background = Brushes.Transparent;
            }
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.VerticalContentAlignment = VerticalAlignment.Stretch;
            b.Height = 28;
            b.CornerRadius = new CornerRadius(9);
            b.Opacity = day.Month == _anchor.Month ? 1 : 0.4;
            _days.Children.Add(b);
            if (chosen && keyboard)
            {
                Ui.FocusSoon(b);
            }
        }
        DrawDay(today);
    }

    void Choose(DateOnly day)
    {
        _chosen = day;
        if (day.Month != _anchor.Month)
        {
            Go(day);
        }
        else
        {
            Draw();
        }
    }

    void DrawDay(DateOnly today)
    {
        _day.Text = (_chosen == today ? "Today, " : "") + _chosen.ToString("dddd d MMMM", CultureInfo.CurrentCulture);
        _list.Children.Clear();
        var events = _events?.Where(e => e.IsOn(_chosen)).OrderByDescending(e => e.AllDay).ThenBy(e => e.Start).ToList();
        if (events is not { Count: > 0 })
        {
            var text = _ui.Label(13, _ui.Secondary);
            text.TextWrapping = TextWrapping.WrapWithOverflow;
            text.Margin = new Thickness(2, 4);
            text.Text = events is not null ? "Nothing planned." : _problem ?? "Reading your calendar…";
            _list.Children.Add(text);
            return;
        }
        foreach (var e in events)
        {
            _list.Children.Add(Row(e));
        }
    }

    Border Row(CalendarEvent e)
    {
        var title = _ui.Label(13, _ui.Text, FontWeight.Medium);
        title.Text = e.Subject;
        var when = _ui.Label(12, _ui.Secondary);
        var link = MeetingLink.Find(e);
        when.Text = e.Range() + (link is null && e.Location.Length > 0 ? $" · {ClipboardHistory.Preview(e.Location, 60)}" : "");
        var row = new DockPanel();
        if (link is not null)
        {
            var join = _ui.TextButton($"Join {link.Service}", () => Joined?.Invoke(link.Uri), small: true);
            AutomationProperties.SetName(join, $"Join {e.Subject} in {link.Service}");
            join.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(join, Dock.Right);
            row.Children.Add(join);
        }
        row.Children.Add(new StackPanel { Spacing = 2, Children = { title, when } });
        return new Border { Background = _ui.Tile, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 7), Child = row };
    }
}
