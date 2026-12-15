using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>The Focus page: the timer, and today's glasses of water.</summary>
sealed class FocusPage : UserControl
{
    readonly Ui _ui;
    readonly TextBlock _time, _status, _glasses, _goal;
    readonly Button _play, _skip, _more, _fewer;
    readonly Dictionary<FocusMode, Button> _modes = [];
    readonly LevelBar _water;

    public event Action? Toggled, Reset, Skipped;
    public event Action<int>? More, WaterAdded;
    public event Action<FocusMode>? ModePicked;

    public FocusPage(Ui ui)
    {
        _ui = ui;
        _time = ui.Label(64, ui.Text, FontWeight.SemiBold);
        _status = ui.Label(14, ui.Secondary);
        _time.HorizontalAlignment = _status.HorizontalAlignment = HorizontalAlignment.Center;
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var mode in Enum.GetValues<FocusMode>())
        {
            modes.Children.Add(_modes[mode] = ui.TextButton(mode.ToString(), () => ModePicked?.Invoke(mode)));
        }
        _play = ui.IconButton(Icons.Play, "Start", () => Toggled?.Invoke(), 48, filled: true);
        _skip = ui.TextButton("Skip", () => Skipped?.Invoke());
        _more = ui.TextButton("+5 min", () => More?.Invoke(5));
        var timer = ui.Card(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 10,
            Children =
            {
                modes, _time, _status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { ui.IconButton(Icons.Reset, "Reset", () => Reset?.Invoke(), 38), _play, _more, _skip },
                },
            },
        });

        _glasses = ui.Label(40, ui.Text, FontWeight.SemiBold);
        _goal = ui.Label(12, ui.Secondary);
        _glasses.HorizontalAlignment = _goal.HorizontalAlignment = HorizontalAlignment.Center;
        _water = new LevelBar { Fill = ui.Accent, Track = ui.Hover, IsHitTestVisible = false, Focusable = false };
        _fewer = ui.IconButton(Icons.Minus, "One glass less", () => WaterAdded?.Invoke(-1), 38);
        var water = ui.Card(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 8,
            Children =
            {
                Ui.Icon(Icons.Glass, ui.Accent, 24), _glasses, _goal, _water,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { _fewer, ui.IconButton(Icons.Plus, "One glass more", () => WaterAdded?.Invoke(1), 38, filled: true) },
                },
            },
        });
        Grid.SetColumn(water, 2);
        Content = new Grid { ColumnDefinitions = new("*,12,160"), Children = { timer, water } };
    }

    public void SetFocus(FocusTimer f, DateTimeOffset now)
    {
        _time.Text = FocusTimer.Format(f.Shown(now));
        string state = f.IsRunning ? "" : f.HasStarted ? "Paused" : "Ready";
        _status.Text = f.Mode == FocusMode.Pomodoro
            ? string.Join(" · ", new[] { f.OnBreak ? "Break" : $"Focus {f.Round} of {f.Rounds}", state }.Where(x => x.Length > 0))
            : state.Length > 0 ? state : "Running";
        Ui.SetIcon(_play, f.IsRunning ? Icons.Pause : Icons.Play, f.IsRunning ? "Pause" : "Start");
        _skip.IsVisible = f.Mode == FocusMode.Pomodoro;
        _more.IsVisible = f.Mode != FocusMode.Stopwatch;
        foreach (var (mode, b) in _modes)
        {
            _ui.Mark(b, mode == f.Mode);
        }
    }

    public void SetWater(int glasses, int goal)
    {
        _glasses.Text = $"{glasses}";
        _goal.Text = $"of {goal} glasses of water";
        _water.Value = (double)glasses / goal;
        _fewer.IsEnabled = glasses > 0;
    }
}
