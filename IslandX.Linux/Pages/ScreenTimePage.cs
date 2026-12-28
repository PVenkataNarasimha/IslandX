using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>
/// The Screen time page: today's total against yesterday, the apps that were in front longest, the hours of
/// the day and the last seven days. It needs IslandX's GNOME extension to know the app in front.
/// </summary>
sealed class ScreenTimePage : UserControl
{
    const int TopApps = 5;

    readonly Ui _ui;
    readonly TextBlock _total, _versus;
    readonly StackPanel _apps = new() { Spacing = 6 };
    readonly Bars _hours, _week;
    readonly UniformGrid _weekDays = new() { Rows = 1 };
    readonly TextBlock _hoursTitle, _weekTitle;
    readonly Grid _shown;
    readonly Panel _root = new();
    readonly TextBlock _offText;
    readonly Button _offButton;
    Action _offClick = () => { };

    public ScreenTimePage(Ui ui)
    {
        _ui = ui;
        var today = ui.Label(12, ui.Secondary);
        today.Text = "Today";
        _total = ui.Label(32, ui.Text, FontWeight.SemiBold);
        _versus = ui.Label(12, ui.Secondary);
        _apps.Margin = new Thickness(0, 10, 0, 0);
        var left = ui.Card(new StackPanel { Children = { today, _total, _versus, _apps } });
        left.Padding = new Thickness(16, 12);

        _hoursTitle = ui.Label(12, ui.Secondary);
        _hours = new Bars { Fill = ui.Accent, Track = ui.Hover, Margin = new Thickness(0, 6, 0, 0) };
        var hourMarks = new UniformGrid { Rows = 1, Children = { Mark("0"), Mark("6"), Mark("12"), Mark("18") } };
        DockPanel.SetDock(_hoursTitle, Dock.Top);
        DockPanel.SetDock(hourMarks, Dock.Bottom);
        var hours = ui.Card(new DockPanel { Children = { _hoursTitle, hourMarks, _hours } });
        hours.Padding = new Thickness(14, 10);

        _weekTitle = ui.Label(12, ui.Secondary);
        _week = new Bars { Fill = ui.Text, Track = ui.Hover, Limit = ui.Accent, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(_weekTitle, Dock.Top);
        DockPanel.SetDock(_weekDays, Dock.Bottom);
        var week = ui.Card(new DockPanel { Children = { _weekTitle, _weekDays, _week } });
        week.Padding = new Thickness(14, 10);

        Grid.SetColumn(hours, 2);
        Grid.SetColumn(week, 2);
        Grid.SetRow(week, 2);
        Grid.SetRowSpan(left, 3);
        _shown = new Grid { ColumnDefinitions = new("250,12,*"), RowDefinitions = new("*,12,*"), Children = { left, hours, week } };

        var off = ui.Off("", "Turn it on", () => _offClick());
        var stack = (StackPanel)off.Child!;
        _offText = (TextBlock)stack.Children[0];
        _offButton = (Button)stack.Children[1];
        _root.Children.AddRange([_shown, off]);
        Content = _root;
        ShowOff(null, null, null);
    }

    TextBlock Mark(string text)
    {
        var t = _ui.Label(10, _ui.Secondary);
        t.Text = text;
        return t;
    }

    /// <summary>Why the page can't show anything yet, and a button that sets it up; all null: it shows the day.</summary>
    public void ShowOff(string? text, string? button, Action? click)
    {
        _shown.IsVisible = text is null;
        _root.Children[1].IsVisible = text is not null;
        _offText.Text = text;
        _offButton.IsVisible = button is not null;
        if (button is not null)
        {
            ((TextBlock)_offButton.Content!).Text = button;
            _offClick = click ?? (() => { });
        }
    }

    public void Show(ScreenTimeDay day, double[] week, DateOnly today, int limitMinutes)
    {
        bool isToday = day.Date == today;
        double total = isToday ? day.TotalSeconds : 0;
        _total.Text = ScreenTimeDay.Format(total);
        // On its own line under the total, so without the summary's leading ", ".
        string versus = week[^2] > 0 ? DailySummary.VersusYesterday(total, week[^2]).TrimStart(',', ' ') : "";
        _versus.Text = versus.Length > 0 ? char.ToUpper(versus[0]) + versus[1..] : "In front, since midnight";

        _apps.Children.Clear();
        var top = isToday ? day.Top(TopApps).ToList() : [];
        double most = top.Count > 0 ? Math.Max(1, top[0].Seconds) : 1;
        foreach (var app in top)
        {
            var name = _ui.Label(12, _ui.Text);
            name.Text = app.Name;
            var time = _ui.Label(12, _ui.Secondary);
            time.Text = ScreenTimeDay.Format(app.Seconds);
            DockPanel.SetDock(time, Dock.Right);
            var bar = new Bars { Fill = _ui.Accent, Track = _ui.Hover, Values = [app.Seconds / most], Horizontal = true, Height = 4, Margin = new Thickness(0, 2, 0, 0) };
            _apps.Children.Add(new StackPanel { Children = { new DockPanel { Children = { time, name } }, bar } });
        }
        if (top.Count == 0)
        {
            var none = _ui.Label(12, _ui.Secondary);
            none.Text = "No apps yet today.";
            _apps.Children.Add(none);
        }

        double[] hours = isToday && day.Hours is { Length: 24 } h ? h : new double[24];
        int peak = Array.IndexOf(hours, hours.Max());
        _hoursTitle.Text = hours.Max() > 0 ? $"By hour · most at {peak}:00" : "By hour";
        _hours.Most = 3600;
        _hours.Values = [.. hours];
        _hours.Highlight = DateTime.Now.Hour;

        double weekTotal = week.Sum();
        _weekTitle.Text = $"Last 7 days · {ScreenTimeDay.Format(weekTotal / 7)} a day";
        _week.Values = [.. week];
        _week.Most = Math.Max(week.Max(), limitMinutes * 60.0);
        _week.LimitValue = limitMinutes > 0 ? limitMinutes * 60.0 : null;
        _week.Highlight = 6;
        _weekDays.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var label = Mark(today.AddDays(i - 6).ToString("ddd", CultureInfo.CurrentCulture)[..1]);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            _weekDays.Children.Add(label);
        }
    }
}

/// <summary>Bars side by side (or one across), the highlighted one full, the others fainter; with a line at a limit.</summary>
sealed class Bars : Control
{
    IReadOnlyList<double> _values = [];

    public IBrush Fill { get; init; } = Brushes.White;
    public IBrush Track { get; init; } = Brushes.Gray;
    public IBrush? Limit { get; init; }
    public bool Horizontal { get; init; }

    /// <summary>The value at the top; 0 or less fits the bars to the highest.</summary>
    public double Most { get; set; }

    public double? LimitValue { get; set; }

    /// <summary>The bar drawn at full strength; -1: all of them.</summary>
    public int Highlight { get; set; } = -1;

    public IReadOnlyList<double> Values
    {
        get => _values;
        set
        {
            _values = value;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext c)
    {
        var size = Bounds.Size;
        if (_values.Count == 0 || size.Width < 2 || size.Height < 2)
        {
            return;
        }
        if (Horizontal)
        {
            double v = Math.Clamp(_values[0], 0, 1), r = size.Height / 2;
            c.DrawRectangle(Track, null, new Rect(size), r, r);
            c.DrawRectangle(Fill, null, new Rect(0, 0, Math.Max(size.Height, size.Width * v), size.Height), r, r);
            return;
        }
        double most = Most > 0 ? Most : Math.Max(1, _values.Max());
        double slot = size.Width / _values.Count, w = Math.Max(2, slot * 0.6);
        for (int i = 0; i < _values.Count; i++)
        {
            double x = i * slot + (slot - w) / 2, h = size.Height * Math.Clamp(_values[i] / most, 0, 1);
            c.DrawRectangle(Track, null, new Rect(x, 0, w, size.Height), w / 2, w / 2);
            if (h > 0)
            {
                using (c.PushOpacity(Highlight < 0 || Highlight == i ? 1 : 0.55))
                {
                    c.DrawRectangle(Fill, null, new Rect(x, size.Height - Math.Max(h, w), w, Math.Max(h, w)), w / 2, w / 2);
                }
            }
        }
        if (Limit is not null && LimitValue is { } limit)
        {
            double y = size.Height * (1 - Math.Clamp(limit / most, 0, 1));
            c.DrawLine(new Pen(Limit, 1.2, new DashStyle([3, 3], 0)), new Point(0, y), new Point(size.Width, y));
        }
    }
}
