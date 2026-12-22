using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>A choice in a drop-down: the stored value and what the user sees.</summary>
public sealed record Option(object Value, string Label);

/// <summary>
/// State behind the settings window. It edits a private copy of the
/// settings; every edit is published (normalized) through <see cref="Changed"/>,
/// which applies it to the island and saves it.
/// </summary>
public sealed class SettingsViewModel : INotifyPropertyChanged
{
    bool _refreshingMonitors;

    public SettingsViewModel(IslandSettings current)
    {
        Settings = IslandJson.Clone(current);
        RefreshMonitors();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised with a normalized copy after every change.</summary>
    public event Action<IslandSettings>? Changed;

    /// <summary>The copy the controls edit.</summary>
    public IslandSettings Settings { get; private set; }

    public string CurrentThemeName => Settings.Theme.Name;

    public IReadOnlyList<Option> Shapes { get; } =
    [
        new(IslandShape.Notch, "Notch: grows out of the top edge"),
        new(IslandShape.Island, "Island: a pill floating below the edge"),
        new(IslandShape.Line, "Line: a slim bar along the top"),
    ];

    public IReadOnlyList<Option> MotionStyleOptions { get; } =
    [
        new(MotionStyle.Calm, "Calm: slower, no bounce"),
        new(MotionStyle.Smooth, "Smooth: quick, settles softly"),
        new(MotionStyle.Bouncy, "Bouncy: springs past and back"),
    ];

    public IReadOnlyList<Option> ClockFormats { get; } =
    [
        new(ClockFormat.Windows, "As Windows shows it"),
        new(ClockFormat.TwelveHour, "12-hour (3:05 PM)"),
        new(ClockFormat.TwentyFourHour, "24-hour (15:05)"),
    ];

    public ObservableCollection<Option> Monitors { get; } = [];

    public IReadOnlyList<IslandTheme> Presets { get; } = ThemePresets.All();

    /// <summary>The built-in themes' names, for the light-mode and dark-mode choices.</summary>
    public IReadOnlyList<string> ThemeNames { get; } = [.. ThemePresets.All().Select(t => t.Name)];

    /// <summary>Lives in the registry, not in settings.json. Errors are reported through <see cref="Error"/>.</summary>
    public bool StartWithWindows
    {
        get => Autostart.IsEnabled();
        set
        {
            try
            {
                if (Autostart.SetEnabled(value) is { } refused)
                {
                    Error?.Invoke(refused);
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
            {
                Error?.Invoke($"IslandX couldn't change the startup setting: {e.Message}");
            }
            OnPropertyChanged();
        }
    }

    /// <summary>Messages to show the user.</summary>
    public event Action<string>? Error;

    /// <summary>Called by the window after a control changed a setting at <paramref name="bindingPath"/>.</summary>
    public void OnEdited(string bindingPath)
    {
        if (_refreshingMonitors)
        {
            return; // The monitor list is being rebuilt; RefreshMonitors restores the choice.
        }
        Publish();
    }

    /// <summary>Shows settings that changed outside the window (the file was edited).</summary>
    public void Reload(IslandSettings settings)
    {
        Settings = IslandJson.Clone(settings);
        RefreshAll();
    }

    public void ApplyTheme(IslandTheme theme)
    {
        Settings.Theme = IslandJson.Clone(theme);
        ThemePresets.Picked(Settings, theme.Name, SystemTheme.IsLight());
        RefreshAll();
        Publish();
    }

    /// <summary>The Controls page's shortcuts, in order.</summary>
    public void SetShortcuts(IEnumerable<string> ids)
    {
        Settings.ControlShortcutIds = ControlShortcuts.Clean(ids);
        Publish();
    }

    /// <summary>Keys for one action ("" turns it off). The boxes keep their text: no refresh, so the focus stays.</summary>
    public void SetActionShortcut(string id, string hotkey)
    {
        Settings.Shortcuts = Shortcuts.Clean(new(Settings.Shortcuts) { [id] = hotkey });
        Publish();
    }

    /// <summary>For buttons that set a value directly (e.g. "Use the accent colour").</summary>
    public void Edit(Action<IslandSettings> edit)
    {
        edit(Settings);
        RefreshAll();
        Publish();
    }

    public IReadOnlyList<Option> TemperatureUnits { get; } =
    [
        new(TemperatureUnit.Auto, "Automatic (your Windows region)"),
        new(TemperatureUnit.Celsius, "Celsius (°C)"),
        new(TemperatureUnit.Fahrenheit, "Fahrenheit (°F)"),
    ];

    public void ResetAll()
    {
        // Current format: otherwise the next start would run the old migrations again on the fresh settings.
        Settings = new IslandSettings { SettingsVersion = IslandSettings.CurrentVersion };
        RefreshAll();
        Publish();
    }

    // Monitors

    public void RefreshMonitors()
    {
        // Emptying the list makes the bound drop-down write null into
        // Settings.Monitor; ignore that and restore the user's choice after.
        string chosen = Settings.Monitor ?? IslandSettings.PrimaryMonitor;
        _refreshingMonitors = true;
        try
        {
            Monitors.Clear();
            Monitors.Add(new Option(IslandSettings.PrimaryMonitor, "Primary display"));
            Monitors.Add(new Option(IslandSettings.ActiveMonitor, "The display of the window in front"));
            foreach (var m in DisplayMonitors.Enumerate())
            {
                Monitors.Add(new Option(m.Device, m.Label));
            }
            if (!Monitors.Any(o => string.Equals((string)o.Value, chosen, StringComparison.OrdinalIgnoreCase)))
            {
                Monitors.Add(new Option(chosen, $"{chosen.TrimStart('\\', '.')} (not connected: using the primary display)"));
            }
        }
        finally
        {
            _refreshingMonitors = false;
        }
        Settings.Monitor = chosen;
        RefreshAll();
    }

    void Publish() => Changed?.Invoke(IslandJson.Clone(Settings).Normalize());

    /// <summary>Makes every control re-read its value.</summary>
    void RefreshAll()
    {
        // A new instance: WPF may not re-read nested paths when the same object is reported changed.
        Settings = IslandJson.Clone(Settings);
        OnPropertyChanged(nameof(Settings));
        OnPropertyChanged(nameof(CurrentThemeName));
    }

    void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
