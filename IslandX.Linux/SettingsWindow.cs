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
    readonly CheckBox _weather;
    IslandSettings _s;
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

        _weather = Check("Show the weather (type your city on the island's Weather page)", _s.WeatherEnabled, v => _s.WeatherEnabled = v);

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
                    Check("The battery is charged", _s.ChargedActivity, v => _s.ChargedActivity = v),
                    Row("Charged at (%)", Number(_s.ChargedPercent, 50, 100, v => _s.ChargedPercent = v)),
                    Check("Screen brightness changes", _s.BrightnessActivity, v => _s.BrightnessActivity = v),
                    Check("The internet connection drops or comes back", _s.NetworkActivity, v => _s.NetworkActivity = v),
                    Check("A Bluetooth device connects or disconnects", _s.BluetoothActivity, v => _s.BluetoothActivity = v),
                    Check("A browser finishes a download", _s.DownloadActivity, v => _s.DownloadActivity = v),
                    Check("A screenshot is saved", _s.ScreenshotActivity, v => _s.ScreenshotActivity = v),

                    Heading("Focus"),
                    Row("Focus (minutes)", Number(_s.FocusMinutes, 1, 180, v => _s.FocusMinutes = v)),
                    Row("Break (minutes)", Number(_s.BreakMinutes, 1, 60, v => _s.BreakMinutes = v)),
                    Row("Timer (minutes)", Number(_s.TimerMinutes, 1, 600, v => _s.TimerMinutes = v)),
                    Check("Show the running timer on the closed island", _s.FocusOnIsland, v => _s.FocusOnIsland = v),

                    Heading("Breaks and water"),
                    Check("Remind me to rest my eyes and to stretch", _s.BreakReminders, v => _s.BreakReminders = v),
                    Row("Eyes (minutes)", Number(_s.EyeBreakMinutes, 0, 120, v => _s.EyeBreakMinutes = v)),
                    Row("Stretch (minutes)", Number(_s.StretchBreakMinutes, 0, 240, v => _s.StretchBreakMinutes = v)),
                    Hint("They count time at the keyboard and mouse without a pause. 0 turns one off."),
                    Row("Water (glasses)", Number(_s.WaterGoal, 1, 30, v => _s.WaterGoal = v, step: 1)),

                    Heading("Weather"),
                    _weather,
                    Row("Temperature", Choice([(TemperatureUnit.Auto, "As Ubuntu's region"), (TemperatureUnit.Celsius, "Celsius"), (TemperatureUnit.Fahrenheit, "Fahrenheit")],
                        _s.TemperatureUnit, v => _s.TemperatureUnit = v)),
                    Hint("From Open-Meteo, a free weather service. Only the city's name and place are sent."),

                    Hint($"\nIslandX {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)} for Ubuntu. Settings and notes stay on this PC."),
                },
            },
        };
    }

    /// <summary>The island changed its settings itself: later changes here build on those.</summary>
    public void TakeOver(IslandSettings current)
    {
        _s = IslandJson.Clone(current);
        _weather.IsChecked = _s.WeatherEnabled;
    }

    static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.Wrap };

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

    NumericUpDown Number(int value, int min, int max, Action<int> set, int step = 5)
    {
        var box = new NumericUpDown { Value = value, Minimum = min, Maximum = max, Increment = step, FormatString = "0" };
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
