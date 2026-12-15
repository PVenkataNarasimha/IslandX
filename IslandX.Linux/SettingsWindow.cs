using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>An ordinary window with IslandX's options. Every change applies and is saved at once.</summary>
sealed class SettingsWindow : Window
{
    readonly IslandSettings _s;
    readonly Action<IslandSettings> _changed;

    public SettingsWindow(IslandSettings current, Action<IslandSettings> changed)
    {
        _s = IslandJson.Clone(current);
        _changed = changed;
        Title = "IslandX Settings";
        Width = 520;
        Height = 640;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ApplyVariant();

        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = Brushes.IndianRed };
        var startup = new CheckBox { Content = "Start IslandX when I log in", IsChecked = Autostart.IsEnabled };
        startup.IsCheckedChanged += (_, _) =>
        {
            string? error = Autostart.SetEnabled(startup.IsChecked == true);
            note.IsVisible = error is not null;
            note.Text = $"That didn't work: {error}";
        };

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 12,
                Children =
                {
                    Heading("General"),
                    startup, note,
                    Row("Your name", Text(_s.GreetingName, "For the greeting", v => _s.GreetingName = v)),
                    Row("Clock", Choice([(ClockFormat.Windows, "As Ubuntu shows it"), (ClockFormat.TwelveHour, "12-hour (3:05 PM)"), (ClockFormat.TwentyFourHour, "24-hour (15:05)")],
                        _s.ClockFormat, v => _s.ClockFormat = v)),

                    Heading("Appearance"),
                    Row("Theme", Choice([.. ThemePresets.All().Select(t => (t.Name, t.Name))], _s.Theme.Name, name =>
                    {
                        _s.Theme = ThemePresets.Find(name) ?? ThemePresets.Default();
                        ApplyVariant();
                    })),
                    Row("Motion", Choice([(MotionStyle.Calm, "Calm: slower, no bounce"), (MotionStyle.Smooth, "Smooth: quick, settles softly"), (MotionStyle.Bouncy, "Bouncy: springs past and back")],
                        _s.MotionStyle, v => _s.MotionStyle = v)),

                    Heading("Music"),
                    Check("Show what's playing", _s.MusicEnabled, v => _s.MusicEnabled = v),
                    Check("Open the island for a moment when a new song starts", _s.MusicShowOnTrackChange, v => _s.MusicShowOnTrackChange = v),
                    Check("Take colours from the album picture", _s.MusicArtColors, v => _s.MusicArtColors = v),
                    Check("Also from web browsers", _s.MusicFromBrowsers, v => _s.MusicFromBrowsers = v),

                    Heading("Messages on the island"),
                    Check("Volume changes", _s.VolumeActivity, v => _s.VolumeActivity = v),
                    Check("Charging and low battery", _s.BatteryActivities, v => _s.BatteryActivities = v),

                    Heading("Focus"),
                    Row("Focus (minutes)", Minutes(_s.FocusMinutes, 1, 180, v => _s.FocusMinutes = v)),
                    Row("Break (minutes)", Minutes(_s.BreakMinutes, 1, 60, v => _s.BreakMinutes = v)),
                    Row("Timer (minutes)", Minutes(_s.TimerMinutes, 1, 600, v => _s.TimerMinutes = v)),
                    Check("Show the running timer on the closed island", _s.FocusOnIsland, v => _s.FocusOnIsland = v),

                    new TextBlock
                    {
                        Text = $"IslandX {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)} for Ubuntu. Settings and notes stay on this PC.",
                        Opacity = 0.6,
                        Margin = new Thickness(0, 16, 0, 0),
                        TextWrapping = TextWrapping.Wrap,
                    },
                },
            },
        };
    }

    void ApplyVariant() => RequestedThemeVariant = _s.Theme.IsLight() ? ThemeVariant.Light : ThemeVariant.Dark;

    static TextBlock Heading(string text) => new() { Text = text, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 0) };

    static DockPanel Row(string label, Control control)
    {
        var text = new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(control, label);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        DockPanel.SetDock(text, Dock.Left);
        return new DockPanel { Children = { text, control } };
    }

    CheckBox Check(string label, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = label, IsChecked = value };
        box.IsCheckedChanged += (_, _) => Change(() => set(box.IsChecked == true));
        return box;
    }

    ComboBox Choice<T>((T Value, string Label)[] options, object? current, Action<T> set)
    {
        var box = new ComboBox { ItemsSource = options.Select(o => o.Label).ToList(), SelectedIndex = Array.FindIndex(options, o => Equals(o.Value, current)) };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
            {
                Change(() => set(options[box.SelectedIndex].Value));
            }
        };
        return box;
    }

    TextBox Text(string value, string hint, Action<string> set)
    {
        var box = new TextBox { Text = value, PlaceholderText = hint, MaxLength = IslandText.NameMaxLength };
        box.TextChanged += (_, _) =>
        {
            if (box.Text != value)
            {
                value = box.Text ?? "";
                Change(() => set(value));
            }
        };
        return box;
    }

    NumericUpDown Minutes(int value, int min, int max, Action<int> set)
    {
        var box = new NumericUpDown { Value = value, Minimum = min, Maximum = max, Increment = 5, FormatString = "0" };
        box.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } v)
            {
                Change(() => set((int)v));
            }
        };
        return box;
    }

    void Change(Action change)
    {
        change();
        _changed(_s);
    }
}
