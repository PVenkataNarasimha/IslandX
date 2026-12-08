using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security;
using System.Windows.Media;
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
    readonly ThemeLibrary _library;
    IReadOnlyList<string>? _fonts;
    bool _refreshingMonitors;

    public SettingsViewModel(IslandSettings current, ThemeLibrary library)
    {
        _library = library;
        Settings = IslandJson.Clone(current);
        RefreshMonitors();
        RefreshSavedThemes();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised with a normalized copy after every change.</summary>
    public event Action<IslandSettings>? Changed;

    /// <summary>The copy the controls edit.</summary>
    public IslandSettings Settings { get; private set; }

    public string CurrentThemeName => Settings.Theme.Name;

    public IReadOnlyList<Option> Anchors { get; } =
    [
        new(Anchor.Center, "Top center"),
        new(Anchor.Left, "Top left"),
        new(Anchor.Right, "Top right"),
    ];

    public IReadOnlyList<Option> Triggers { get; } =
    [
        new(ExpandTrigger.HoverAndClick, "Hover to preview, click to open"),
        new(ExpandTrigger.Click, "Click only"),
        new(ExpandTrigger.Hover, "Hover only"),
    ];

    public IReadOnlyList<Option> Motions { get; } =
    [
        new(MotionPreference.System, "Follow Windows (Animation effects)"),
        new(MotionPreference.Full, "Full: springs with bounce"),
        new(MotionPreference.Reduced, "Reduced: short and calm"),
        new(MotionPreference.Off, "Off: no animation"),
    ];

    public IReadOnlyList<Option> Shapes { get; } =
    [
        new(IslandShape.Notch, "Notch: grows out of the top edge"),
        new(IslandShape.Island, "Island: a pill floating below the edge"),
        new(IslandShape.Line, "Line: a slim bar along the top"),
    ];

    public IReadOnlyList<Option> IdleLayouts { get; } =
    [
        new(IdleLayout.Corners, "Corners: time left, battery right"),
        new(IdleLayout.Center, "Center: date, time and weather"),
    ];

    public IReadOnlyList<Option> MessageFinishes { get; } =
    [
        new(MessageFinish.Gradient, "Gradient: your colour into a partner hue"),
        new(MessageFinish.Solid, "Solid: just your colour"),
    ];

    public IReadOnlyList<Option> MessageAnimations { get; } =
    [
        new(MessageAnimation.Slide, "Slide in"),
        new(MessageAnimation.Fade, "Fade in"),
        new(MessageAnimation.TypeOn, "Type on, letter by letter"),
        new(MessageAnimation.Scroll, "Scroll across"),
        new(MessageAnimation.Pulse, "Pulse"),
    ];

    public IReadOnlyList<Option> IdleStyles { get; } =
    [
        new(IdleStyle.Clock, "Clock: the time in the pill"),
        new(IdleStyle.Minimal, "Minimal: a plain pill with status dots"),
    ];

    public IReadOnlyList<Option> ClockFormats { get; } =
    [
        new(ClockFormat.Windows, "As Windows shows it"),
        new(ClockFormat.TwelveHour, "12-hour (3:05 PM)"),
        new(ClockFormat.TwentyFourHour, "24-hour (15:05)"),
    ];

    public IReadOnlyList<Option> BatteryCompactStyles { get; } =
    [
        new(BatteryCompactStyle.Dot, "A colored dot"),
        new(BatteryCompactStyle.Percent, "The percentage"),
        new(BatteryCompactStyle.Off, "Nothing"),
    ];

    public IReadOnlyList<Option> FrameSteps { get; } =
    [
        new(0, "Automatic: 60-75 fps on any display (recommended)"),
        new(1, "Every frame: smoothest (144 fps on a 144 Hz screen, about twice the CPU)"),
        new(2, "Every 2nd frame: less CPU (72 fps on 144 Hz)"),
        new(3, "Every 3rd frame: least CPU (48 fps on 144 Hz)"),
    ];

    public ObservableCollection<Option> Monitors { get; } = [];

    public IReadOnlyList<IslandTheme> Presets { get; } = ThemePresets.All();

    public ObservableCollection<IslandTheme> SavedThemes { get; } = [];

    /// <summary>Installed fonts, loaded when first needed.</summary>
    public IReadOnlyList<string> FontFamilies => _fonts ??=
        Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();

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
        if (bindingPath.StartsWith("Settings.Theme.", StringComparison.Ordinal))
        {
            Settings.Theme.Name = IslandTheme.CustomName; // An edited preset is the user's own theme.
            OnPropertyChanged(nameof(CurrentThemeName));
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
        RefreshAll();
        Publish();
    }

    /// <summary>The Controls page's shortcuts, in order.</summary>
    public void SetShortcuts(IEnumerable<string> ids)
    {
        Settings.ControlShortcutIds = ControlShortcuts.Clean(ids);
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

    public IReadOnlyList<Option> Presences { get; } =
    [
        new(IslandPresence.Normal, "Normal: the island as chosen above"),
        new(IslandPresence.Minimal, "Minimal: a small arrow, hover to peek"),
        new(IslandPresence.Hidden, "Hidden: nothing on screen (tray or shortcut)"),
    ];

    public IReadOnlyList<Option> EdgeStyles { get; } =
    [
        new(EdgeLightStyle.TwinComets, "Twin comets: two lights meet at the bottom"),
        new(EdgeLightStyle.Comet, "Comet: one light travels the outline"),
        new(EdgeLightStyle.Breathe, "Breathe: the outline glows softly"),
    ];

    public IReadOnlyList<Option> EdgeSpeeds { get; } =
    [
        new(EdgeLightSpeed.Slow, "Slow"),
        new(EdgeLightSpeed.Normal, "Normal"),
        new(EdgeLightSpeed.Fast, "Fast"),
    ];

    public IReadOnlyList<Option> EdgeWhens { get; } =
    [
        new(EdgeLightWhen.OnEvents, "On events and hover, then it fades"),
        new(EdgeLightWhen.Always, "Always (uses some CPU)"),
    ];

    public void SetAnimationSpeed(double speed)
    {
        Settings.AnimationSpeed = speed;
        RefreshAll();
        Publish();
    }

    public void ResetAll()
    {
        Settings = new IslandSettings();
        RefreshAll();
        Publish();
    }

    // My themes

    public void SaveTheme(string name)
    {
        var theme = IslandJson.Clone(Settings.Theme);
        theme.Name = name.Trim();
        theme.Normalize();
        Try(() => _library.Save(theme), "save the theme");
        Settings.Theme.Name = theme.Name;
        RefreshSavedThemes();
        RefreshAll();
        Publish();
    }

    public void DeleteTheme(IslandTheme theme)
    {
        Try(() => _library.Delete(theme.Name), "delete the theme");
        RefreshSavedThemes();
    }

    /// <summary>Validates the file, adds it to My themes and applies it.</summary>
    public void ImportTheme(string path)
    {
        try
        {
            var theme = ThemeLibrary.Read(path);
            _library.Save(theme);
            RefreshSavedThemes();
            ApplyTheme(theme);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Error?.Invoke($"IslandX couldn't import this theme. {e.Message}");
        }
    }

    public void ExportTheme(string path)
    {
        var theme = IslandJson.Clone(Settings.Theme).Normalize();
        Try(() => ThemeLibrary.Export(theme, path), "export the theme");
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

    void RefreshSavedThemes()
    {
        SavedThemes.Clear();
        foreach (var t in _library.LoadAll())
        {
            SavedThemes.Add(t);
        }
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

    void Try(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error?.Invoke($"IslandX couldn't {what}: {e.Message}");
        }
    }

    void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
