using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The Focus page's extras (rounds, +1/+5 min, timer presets), water, and screen time by week.</summary>
public partial class DashboardView
{
    static readonly int[] TimerPresets = [5, 10, 15, 25];
    bool _screenWeek;
    double[] _weekDays = new double[7];
    DateOnly _weekEnd;
    int _limitMinutes;
    string _todayTotal = "";

    public event Action<int>? FocusAddMinutes, TimerPresetChosen;

    void InitTimers()
    {
        Inner(FocusPlus1, () => FocusAddMinutes?.Invoke(1));
        Inner(FocusPlus5, () => FocusAddMinutes?.Invoke(5));
        foreach (int m in TimerPresets)
        {
            var chip = new Button { Style = (Style)Resources["PillButton"], Content = $"{m}m", Margin = new Thickness(0, 0, 4, 0), Tag = m };
            chip.Click += (_, _) => TimerPresetChosen?.Invoke(m);
            FocusPresets.Children.Add(chip);
        }
        WaterPlus.Click += (_, _) => WaterAdd?.Invoke();
        WaterMinus.Click += (_, _) => WaterRemove?.Invoke();
        ScreenTodayButton.Click += (_, _) => SetScreenView(false);
        ScreenWeekButton.Click += (_, _) => SetScreenView(true);
        for (int i = 0; i < 7; i++)
        {
            var bar = new Border { Style = (Style)Resources["Bar"], Width = 14, Height = 2, VerticalAlignment = VerticalAlignment.Bottom };
            var day = new TextBlock { Style = (Style)Resources["Small"], HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
            var cell = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(day, Dock.Bottom);
            cell.Children.Add(day);
            cell.Children.Add(bar);
            ScreenDayBars.Children.Add(cell);
        }
        SetScreenView(false);
    }

    public event Action? WaterRemove;

    /// <summary>Focus page: "Focus 1 of 4", which extras fit the mode, and the chosen timer length.</summary>
    void SetFocusExtras(FocusTimer f, int timerMinutes)
    {
        if (f.Mode == FocusMode.Pomodoro)
        {
            FocusPageStatus.Text = (f.OnBreak ? $"Break after round {f.Round} of {f.Rounds}" : $"Focus {f.Round} of {f.Rounds}")
                                   + " · " + (f.IsRunning ? "running" : f.HasStarted ? "paused" : "ready");
        }
        FocusPlus1.Visibility = FocusPlus5.Visibility = Vis(f.Mode != FocusMode.Stopwatch);
        FocusPresets.Visibility = Vis(f.Mode == FocusMode.Timer);
        foreach (Button chip in FocusPresets.Children)
        {
            bool on = (int)chip.Tag == timerMinutes;
            chip.Background = on ? _text : _hover;
            chip.Foreground = on ? _back : _text;
        }
    }

    int _timerMinutes = 10;

    public void SetTimerMinutes(int minutes) => _timerMinutes = minutes;

    void SetWaterPage(int glasses, int goal)
    {
        WaterPageCount.Text = $"{glasses}/{goal}";
        WaterGlasses.Children.Clear();
        for (int i = 0; i < Math.Min(goal, 12); i++)
        {
            WaterGlasses.Children.Add(new Border
            {
                Width = 8,
                Height = 12,
                Margin = new Thickness(1.5),
                CornerRadius = new CornerRadius(1, 1, 3, 3),
                Background = i < glasses ? WaterBlue : _track,
            });
        }
    }

    static readonly Brush WaterBlue = Frozen(new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA)));

    // Screen time: today by hour, or the last seven days

    public void SetScreenWeek(double[] days, DateOnly today, int limitMinutes)
    {
        _weekDays = days;
        _weekEnd = today;
        _limitMinutes = limitMinutes;
        double max = Math.Max(days.Max(), Math.Max(limitMinutes * 60.0, 3600));
        for (int i = 0; i < 7; i++)
        {
            var cell = (DockPanel)ScreenDayBars.Children[i];
            var bar = (Border)cell.Children[1];
            var label = (TextBlock)cell.Children[0];
            var date = today.AddDays(i - 6);
            label.Text = date.ToString("ddd", System.Globalization.CultureInfo.CurrentCulture)[..2];
            bar.Height = Math.Max(2, 128 * Math.Clamp(days[i] / max, 0, 1));
            bar.Background = i == 6 ? _text : limitMinutes > 0 && days[i] >= limitMinutes * 60.0 ? Red : _track;
            bar.ToolTip = $"{date:dddd}: {ScreenTimeDay.Format(days[i])}";
        }
        SetScreenView(_screenWeek);
    }

    void SetScreenView(bool week)
    {
        _screenWeek = week;
        ScreenHourBars.Visibility = Vis(!week);
        ScreenDayBars.Visibility = Vis(week);
        ScreenPageLabel.Text = week ? "WEEK" : "TODAY";
        if (_todayTotal.Length == 0)
        {
            _todayTotal = ScreenPageTotal.Text;
        }
        double avg = _weekDays.Where(d => d > 0).DefaultIfEmpty(0).Average();
        ScreenPageTotal.Text = week ? ScreenTimeDay.Format(avg) : _todayTotal;
        string limit = _limitMinutes <= 0 ? ""
            : _weekDays[6] >= _limitMinutes * 60.0 ? $" · past your {ScreenTimeDay.Format(_limitMinutes * 60.0)} limit"
            : $" · {ScreenTimeDay.Format(_limitMinutes * 60.0 - _weekDays[6])} left of your limit";
        ScreenPageFoot.Text = (week ? "Daily average" : "Midnight → now, per hour") + limit;
        foreach (var (b, on) in new[] { (ScreenTodayButton, !week), (ScreenWeekButton, week) })
        {
            b.Background = on ? _text : _hover;
            b.Foreground = on ? _back : _text;
        }
    }
}
