using System.Text.Json.Serialization;

namespace IslandX.Core;

public enum Anchor { Center, Left, Right }

public enum ExpandTrigger { HoverAndClick, Click, Hover }

/// <summary>System follows Windows' "Animation effects" setting; Off changes size instantly.</summary>
public enum MotionPreference { System, Full, Reduced, Off }

/// <summary>
/// Everything IslandX stores in settings.json. Sizes are in DIPs (1/96 inch),
/// so they look the same at every display scale. Defaults and ranges match
/// the C++ version. "Start with Windows" is not here: the registry Run key
/// is its only source of truth.
/// </summary>
public sealed class IslandSettings
{
    public const string PrimaryMonitor = "primary";

    /// <summary>Follow the monitor of the window in front.</summary>
    public const string ActiveMonitor = "active";

    // Position
    public Anchor Anchor { get; set; } = Anchor.Center;
    public int OffsetX { get; set; }
    public int OffsetY { get; set; } = 8;

    /// <summary>"primary", "active", or a display device name such as \\.\DISPLAY2.</summary>
    public string Monitor { get; set; } = PrimaryMonitor;

    /// <summary>Drag the closed island to move it anywhere; off, it stays where it is.</summary>
    public bool AllowDrag { get; set; } = true;

    /// <summary>Where it was dragged to, on <see cref="Screen"/>; null: where the three settings at the top say.</summary>
    public IslandPlace? Place { get; set; }

    /// <summary>Set by a drag to another screen. <see cref="Monitor"/> stays what the user chose, for the way back.</summary>
    public DraggedScreen? DraggedTo { get; set; }

    /// <summary>The screen the island is on: where it was dragged to, or <see cref="Monitor"/>.</summary>
    [JsonIgnore]
    public string Screen => DraggedTo is { } d && d.From == Monitor ? d.To : Monitor;

    [JsonIgnore]
    public bool IsMoved => Place is not null || Anchor != Anchor.Center || OffsetX != 0 || Screen != Monitor;

    /// <summary>After a drag, on <paramref name="screen"/>. The top middle is where the island is by itself.</summary>
    public void MoveTo(IslandPlace? place, string screen)
    {
        DraggedTo = screen == Monitor ? null : new(Monitor, screen);
        (Anchor, OffsetX) = (Anchor.Center, 0);
        Place = place is { IsHome: false } ? place : null;
    }

    /// <summary>Back to the top middle of the screen chosen in Settings.</summary>
    public void ResetPlace() => MoveTo(null, Monitor);

    // Fullscreen and games
    public bool HideInFullscreen { get; set; } = true;

    /// <summary>Program file names (e.g. "valorant.exe") that hide the island while they are in front.</summary>
    public List<string> ExcludedApps { get; set; } = [];

    /// <summary>Format of this file. 0 = written before 0.16 (see <see cref="Migrate"/>).</summary>
    public int SettingsVersion { get; set; }

    public const int CurrentVersion = 6;

    // Appearance
    public IslandTheme Theme { get; set; } = ThemePresets.Default();

    /// <summary>
    /// The theme follows the system's light or dark mode: LightTheme while it is light, DarkTheme while
    /// it is dark. Theme is still what the island shows; it is switched to the right one.
    /// </summary>
    public bool ThemeFollowsSystem { get; set; }
    public string LightTheme { get; set; } = "macOS Light";
    public string DarkTheme { get; set; } = ThemePresets.DefaultName;

    /// <summary>Scrolling over the island changes the volume; swiping sideways on the music skips the song.</summary>
    public bool IslandScroll { get; set; } = true;

    // Updates (GitHub Releases)
    /// <summary>Check for a new version at startup and every few hours.</summary>
    public bool UpdatesAutoCheck { get; set; } = true;

    /// <summary>Download a found update in the background, ready to install.</summary>
    public bool UpdatesAutoDownload { get; set; } = true;

    /// <summary>Install a downloaded update by itself (IslandX restarts) while the island isn't in use.</summary>
    public bool UpdatesAutoInstall { get; set; }

    public UpdateChannel UpdateChannel { get; set; } = UpdateChannel.Stable;

    /// <summary>Fine outlines on cards, tiles and buttons (Settings and the dashboard). Off: shapes stand apart by shade and spacing.</summary>
    public bool Outlines { get; set; }

    // Interaction
    public ExpandTrigger Trigger { get; set; } = ExpandTrigger.HoverAndClick;
    public int HoverDelayMs { get; set; } = 180;
    public int CollapseDelayMs { get; set; } = 450;

    // Keyboard shortcuts ("" = off)
    public string ToggleHotkey { get; set; } = "Ctrl+Alt+I";
    public string VisibilityHotkey { get; set; } = "Ctrl+Alt+Shift+I";

    /// <summary>Opens the dashboard on a new note, ready to type.</summary>
    public string CaptureHotkey { get; set; } = "Ctrl+Alt+N";

    /// <summary>Shortcuts for the other actions (<see cref="Core.Shortcuts.All"/>), by action id. None until the user picks keys.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];

    /// <summary>The quick-note shortcut starts the note with the text selected in the app in front.</summary>
    public bool CaptureSelection { get; set; } = true;

    // Animation
    /// <summary>1 = normal, 2 = twice as fast, 0.5 = half speed.</summary>
    public double AnimationSpeed { get; set; } = 1.0;

    /// <summary>0 = no overshoot, 100 = very bouncy.</summary>
    public int Bounce { get; set; } = 45;

    /// <summary>0 = content only fades in, 100 = it also zooms in strongly.</summary>
    public int AnimationIntensity { get; set; } = 50;

    /// <summary>The three values above as one choice; not saved itself. Null when they match no style.</summary>
    [JsonIgnore]
    public MotionStyle? MotionStyle
    {
        get => MotionStyles.Of(this);
        set
        {
            if (value is { } style)
            {
                MotionStyles.Apply(this, style);
            }
        }
    }

    public MotionPreference Motion { get; set; } = MotionPreference.System;

    /// <summary>
    /// Draw every Nth display frame while animating: 1 = every frame (144 fps on a 144 Hz screen),
    /// 2 = half (72 fps), 3 = a third (48 fps). 0 = automatic: about 60-75 fps on any display.
    /// Higher saves CPU (measured: half the CPU at 72 fps); the motion itself is unchanged.
    /// </summary>
    public int AnimationFrameStep { get; set; }

    // Music (any app that reports to Windows' media controls)
    public bool MusicEnabled { get; set; } = true;

    /// <summary>Bars that follow the PC's output level while music plays.</summary>
    public bool MusicWaveform { get; set; } = true;

    /// <summary>Open the island for a few seconds when a new track starts.</summary>
    public bool MusicShowOnTrackChange { get; set; } = true;

    /// <summary>While music plays, the bars, the progress bar and the island's light take the album picture's main colour.</summary>
    public bool MusicArtColors { get; set; } = true;

    // Battery (laptops; nothing shows on a PC without a battery)
    /// <summary>Widen the island for a moment when the charger is plugged in or out, or the battery runs low.</summary>
    public bool BatteryActivities { get; set; } = true;

    /// <summary>The battery icon fills up when the charger is plugged in.</summary>
    public bool ChargingAnimation { get; set; } = true;

    /// <summary>Battery level and status next to the clock in the open island.</summary>
    public bool BatteryInPanel { get; set; } = true;

    public BatteryCompactStyle BatteryCompact { get; set; } = BatteryCompactStyle.Dot;
    public int BatteryLowPercent { get; set; } = 20;

    /// <summary>Never above <see cref="BatteryLowPercent"/>.</summary>
    public int BatteryCriticalPercent { get; set; } = 10;

    // System monitor
    /// <summary>A page of CPU, memory, GPU, disk and network use in the open island. Measured only while that page is open.</summary>
    public bool SystemMonitorEnabled { get; set; } = true;

    // Dashboard (opens when the island is clicked)
    /// <summary>Click opens the dashboard; off: a click opens the same small panel as hovering.</summary>
    public bool DashboardEnabled { get; set; } = true;

    /// <summary>Count how long each app is in front, today only, on this PC (screentime.json).</summary>
    public bool ScreenTimeEnabled { get; set; } = true;

    /// <summary>Opt-in. Copied text is kept in memory only, never on disk.</summary>
    public bool ClipboardHistoryEnabled { get; set; }

    /// <summary>
    /// Opt-in: links with IslandX on a phone on the same network, paired once; what is copied goes both ways.
    /// Off, nothing listens on the network.
    /// </summary>
    public bool PhoneLinkEnabled { get; set; }

    /// <summary>
    /// While a phone is linked: the notes, and the texts in the clipboard history, are the same on the phone.
    /// Off, only what is copied goes over.
    /// </summary>
    public bool PhoneSyncEnabled { get; set; } = true;

    /// <summary>Opt-in: the city is sent to Open-Meteo (no account, no key) to get the weather.</summary>
    public bool WeatherEnabled { get; set; }
    public string WeatherCity { get; set; } = "";

    /// <summary>Weather in Celsius or Fahrenheit (Auto follows the Windows region).</summary>
    public TemperatureUnit TemperatureUnit { get; set; }

    /// <summary>The open island's clock: as Windows shows it, or always 12- or 24-hour.</summary>
    public ClockFormat ClockFormat { get; set; } = ClockFormat.Windows;

    /// <summary>The dashboard's Controls page (volume, brightness, Wi-Fi, Bluetooth).</summary>
    public bool ControlsEnabled { get; set; } = true;

    /// <summary>Wi-Fi and Bluetooth switches on the Controls page.</summary>
    public bool ControlsRadios { get; set; } = true;

    /// <summary>Shortcut buttons on the Controls page, in order (ids from ControlShortcuts).</summary>
    public List<string>? ControlShortcutIds { get; set; }

    /// <summary>The dashboard Home widgets, in order (ids from HomeWidgets; null = the default set).</summary>
    public List<string>? HomeWidgetIds { get; set; }

    /// <summary>Dashboard pages the user took off the dock (DashPage names).</summary>
    public List<string> DockHidden { get; set; } = [];

    /// <summary>Glasses of water a day (the Water widget and the Timers page).</summary>
    public int WaterGoal { get; set; } = 8;

    /// <summary>Opt-in, installed version only: other apps' notifications appear on the island (never stored).</summary>
    public bool NotificationsEnabled { get; set; }

    /// <summary>Opt-in, Ubuntu only: notifications show on the island, and Ubuntu's own pop-ups are off meanwhile (they would cover it).</summary>
    public bool NotificationsOnIsland { get; set; }

    /// <summary>IslandX's own quiet mode: notifications go to the history without popping up.</summary>
    public bool NotificationsQuiet { get; set; }

    /// <summary>Quiet while Windows' Focus is on (Windows 11 22H2 and later; read only).</summary>
    public bool NotificationsQuietWithFocus { get; set; } = true;

    /// <summary>How long a notification stays on the island.</summary>
    public int NotificationSeconds { get; set; } = 5;

    /// <summary>Keep notifications in memory (never on disk) for the dashboard's Notifications page.</summary>
    public bool NotificationHistory { get; set; } = true;

    /// <summary>Apps whose notifications IslandX ignores, by display name.</summary>
    public List<string> NotificationMutedApps { get; set; } = [];

    /// <summary>Opt-in, installed version only: the dashboard's Calendar page reads Windows' calendar.</summary>
    public bool CalendarEnabled { get; set; }

    /// <summary>A reminder on the island before each timed event.</summary>
    public bool CalendarReminders { get; set; } = true;

    public int CalendarReminderMinutes { get; set; } = 10;

    /// <summary>A running focus timer counts down on the closed island (music takes precedence).</summary>
    public bool FocusOnIsland { get; set; } = true;

    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public int TimerMinutes { get; set; } = 10;

    /// <summary>Pomodoro focus rounds in a set ("Focus 1 of 4").</summary>
    public int FocusRounds { get; set; } = 4;

    /// <summary>Pomodoro: the next phase starts by itself.</summary>
    public bool FocusAutoStart { get; set; } = true;

    /// <summary>IslandX's notification pop-ups wait while a Pomodoro focus round runs.</summary>
    public bool NotificationsQuietDuringFocus { get; set; } = true;

    /// <summary>Programs (e.g. "youtube.exe") that get a nudge when they come to the front during a focus round.</summary>
    public List<string> DistractingApps { get; set; } = [];

    /// <summary>Websites ("youtube", "instagram.com") that count like distracting apps while their tab is in front in a browser.</summary>
    public List<string> DistractingSites { get; set; } = [];

    /// <summary>
    /// Minutes a day the distracting apps may have together (0 = no limit). Once used up, the island
    /// says so while one is in front, at most every <see cref="AppLimit.Cooldown"/>. Needs screen time.
    /// </summary>
    public int DistractingLimitMinutes { get; set; }

    /// <summary>Opt-in: reminders on the island to rest the eyes and to stretch, after unbroken use.</summary>
    public bool BreakReminders { get; set; }

    /// <summary>Minutes of unbroken use before an eye break (the 20-20-20 rule); 0 = no eye breaks.</summary>
    public int EyeBreakMinutes { get; set; } = 20;

    /// <summary>Minutes of unbroken use before a stretch; 0 = no stretch reminders.</summary>
    public int StretchBreakMinutes { get; set; } = 60;

    /// <summary>Opt-in: once a day the island sums up the day (screen time, focus, water, meetings).</summary>
    public bool DailySummary { get; set; }

    /// <summary>Opt-in: the first time the PC is used in the morning, the day ahead (meetings, weather) on the island.</summary>
    public bool MorningBriefing { get; set; }

    /// <summary>With the daily summary on: on Sundays a summary of the week follows it.</summary>
    public bool WeeklySummary { get; set; } = true;

    /// <summary>Hour of the day (0-23, local) the daily summary appears.</summary>
    public int DailySummaryHour { get; set; } = 18;

    /// <summary>Daily screen-time limit in minutes (0 = none); past it the island says so once a day.</summary>
    public int ScreenTimeLimitMinutes { get; set; }

    // Auto-hide: fade the compact island when it hasn't been used for a while.
    /// <summary>The closed island when nothing plays or happens.</summary>
    public IdleStyle IdleStyle { get; set; } = IdleStyle.Clock;

    /// <summary>Time and battery in the corners (the middle stays clear) or the date, time and weather spread out.</summary>
    public IdleLayout IdleLayout { get; set; } = IdleLayout.Corners;

    // Shape and live activities
    /// <summary>Notch (out of the top edge), Island (floating pill) or Line (slim bar).</summary>
    public IslandShape Shape { get; set; } = IslandShape.Notch;

    /// <summary>A level bar on the island when the volume changes (keyboard keys, the taskbar, any app).</summary>
    public bool VolumeActivity { get; set; } = true;

    /// <summary>Opt-in: a small "Copied" tick when something is copied. Only the kind (text, image, files) is read.</summary>
    public bool CopiedActivity { get; set; }

    /// <summary>"Headphones · Connected" when a paired Bluetooth device connects or disconnects.</summary>
    public bool BluetoothActivity { get; set; } = true;

    /// <summary>"Camera on · Zoom" when an app starts or stops using the camera or a microphone.</summary>
    public bool SensorActivity { get; set; } = true;

    /// <summary>While an app records from a microphone (a call): its name and a timer on the island; a click mutes the microphone.</summary>
    public bool CallTimer { get; set; } = true;

    /// <summary>A thumbnail on the island when a screenshot is saved to Pictures\Screenshots; a click opens it.</summary>
    public bool ScreenshotActivity { get; set; } = true;

    /// <summary>A level bar on the island when the built-in screen's brightness changes (keys, Windows' slider).</summary>
    public bool BrightnessActivity { get; set; } = true;

    /// <summary>"No internet" when the connection drops, "Back online · HomeWiFi" when it returns.</summary>
    public bool NetworkActivity { get; set; } = true;

    /// <summary>"report.pdf · Downloaded" when a browser finishes a download into Downloads; a click shows it in its folder.</summary>
    public bool DownloadActivity { get; set; } = true;

    /// <summary>"Charged · 80%" when charging reaches <see cref="ChargedPercent"/>, so the charger can come out.</summary>
    public bool ChargedActivity { get; set; } = true;

    /// <summary>The charge level for <see cref="ChargedActivity"/>, 50-100.</summary>
    public int ChargedPercent { get; set; } = 100;

    /// <summary>Opt-in: "Caps Lock · On" when Caps Lock or Num Lock is pressed. Only those two keys are read.</summary>
    public bool LockKeysActivity { get; set; }

    /// <summary>"Good morning, Alex!" when IslandX starts and when the PC is unlocked.</summary>
    public bool GreetingEnabled { get; set; } = true;

    /// <summary>The name in the greeting; empty = "Good morning!". Stays on this PC.</summary>
    public string GreetingName { get; set; } = "";

    // Your message (shown with Flash, from Settings or the tray)
    public string MessageText { get; set; } = "";
    public string MessageColor { get; set; } = "#7FE0C8";
    public MessageFinish MessageFinish { get; set; } = MessageFinish.Gradient;
    public MessageAnimation MessageAnimation { get; set; } = MessageAnimation.Slide;

    /// <summary>3 or 5 seconds (any value 2-30 from the file).</summary>
    public int MessageSeconds { get; set; } = 5;

    /// <summary>The message stays until the island is hovered or clicked.</summary>
    public bool MessageUntilTaken { get; set; }

    // Edge light: a light that runs along the island's outline
    public bool EdgeLight { get; set; }
    public EdgeLightStyle EdgeLightStyle { get; set; } = EdgeLightStyle.TwinComets;
    public string EdgeLightColor { get; set; } = "#FFFFFF";

    /// <summary>10-100 %.</summary>
    public int EdgeLightIntensity { get; set; } = 100;
    public EdgeLightSpeed EdgeLightSpeed { get; set; } = EdgeLightSpeed.Normal;
    public EdgeLightWhen EdgeLightWhen { get; set; } = EdgeLightWhen.OnEvents;

    /// <summary>Normal, a small arrow (Minimal) or nothing (Hidden) while nothing happens.</summary>
    public IslandPresence Presence { get; set; } = IslandPresence.Normal;

    /// <summary>Show media that browsers report (videos and ads too), not only music players.</summary>
    public bool MusicFromBrowsers { get; set; } = true;

    /// <summary>The music level bars' colour; "" = the theme's accent.</summary>
    public string MusicBarColor { get; set; } = "";

    public bool AutoHide { get; set; }
    public int AutoHideDelaySeconds { get; set; } = 5;

    /// <summary>Minimum 5 %, so the faded island can still be found and hovered.</summary>
    public int AutoHideOpacity { get; set; } = 15;

    /// <summary>
    /// Clamps every value into its valid range. The file is user-editable,
    /// so nothing in it is trusted. Returns this instance.
    /// </summary>
    public IslandSettings Normalize()
    {
        var d = new IslandSettings();
        if (!Enum.IsDefined(Anchor)) Anchor = d.Anchor;
        if (!Enum.IsDefined(Trigger)) Trigger = d.Trigger;
        if (!Enum.IsDefined(Motion)) Motion = d.Motion;
        if (!Enum.IsDefined(TemperatureUnit)) TemperatureUnit = d.TemperatureUnit;
        if (!Enum.IsDefined(BatteryCompact)) BatteryCompact = d.BatteryCompact;
        if (!Enum.IsDefined(ClockFormat)) ClockFormat = d.ClockFormat;
        if (!Enum.IsDefined(UpdateChannel)) UpdateChannel = d.UpdateChannel;
        BatteryLowPercent = Math.Clamp(BatteryLowPercent, 5, 50);
        BatteryCriticalPercent = Math.Clamp(BatteryCriticalPercent, 1, BatteryLowPercent);
        ChargedPercent = Math.Clamp(ChargedPercent, 50, 100);
        WeatherCity = (WeatherCity ?? "").Trim();
        if (WeatherCity.Length > 100) WeatherCity = WeatherCity[..100];
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 180);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 60);
        TimerMinutes = Math.Clamp(TimerMinutes, 1, 600);
        FocusRounds = Math.Clamp(FocusRounds, 1, 12);
        EyeBreakMinutes = Math.Clamp(EyeBreakMinutes, 0, 120);
        StretchBreakMinutes = Math.Clamp(StretchBreakMinutes, 0, 240);
        DailySummaryHour = Math.Clamp(DailySummaryHour, 0, 23);
        ScreenTimeLimitMinutes = Math.Clamp(ScreenTimeLimitMinutes, 0, 24 * 60);
        DistractingLimitMinutes = Math.Clamp(DistractingLimitMinutes, 0, 24 * 60);
        OffsetX = Math.Clamp(OffsetX, -4000, 4000);
        OffsetY = Math.Clamp(OffsetY, 0, 400);
        Place = Place?.Normalize();
        if (string.IsNullOrWhiteSpace(Monitor)) Monitor = PrimaryMonitor;
        if (Screen == Monitor || string.IsNullOrWhiteSpace(DraggedTo?.To)) DraggedTo = null;
        ExcludedApps = NormalizeAppNames(ExcludedApps);
        DistractingApps = NormalizeAppNames(DistractingApps);
        DistractingSites = SiteMatch.Normalize(DistractingSites);
        NotificationSeconds = Math.Clamp(NotificationSeconds, 2, 30);
        CalendarReminderMinutes = Math.Clamp(CalendarReminderMinutes, 1, 120);
        NotificationMutedApps = (NotificationMutedApps ?? []).Select(a => (a ?? "").Trim()).Where(a => a.Length is > 0 and <= 200)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(200).ToList();
        (Theme ??= ThemePresets.Default()).Normalize();
        LightTheme = ThemePresets.Find(LightTheme)?.Name ?? d.LightTheme;
        DarkTheme = ThemePresets.Find(DarkTheme)?.Name ?? d.DarkTheme;
        HoverDelayMs = Math.Clamp(HoverDelayMs, 0, 3000);
        CollapseDelayMs = Math.Clamp(CollapseDelayMs, 0, 5000);
        ToggleHotkey = NormalizeHotkey(ToggleHotkey);
        VisibilityHotkey = NormalizeHotkey(VisibilityHotkey);
        CaptureHotkey = NormalizeHotkey(CaptureHotkey);
        Shortcuts = Core.Shortcuts.Clean(Shortcuts);
        AnimationSpeed = Values.Finite(AnimationSpeed, d.AnimationSpeed, 0.25, 4);
        Bounce = Math.Clamp(Bounce, 0, 100);
        AnimationIntensity = Math.Clamp(AnimationIntensity, 0, 100);
        AnimationFrameStep = Math.Clamp(AnimationFrameStep, 0, 3);
        AutoHideDelaySeconds = Math.Clamp(AutoHideDelaySeconds, 1, 600);
        AutoHideOpacity = Math.Clamp(AutoHideOpacity, 5, 100);
        ControlShortcutIds = ControlShortcuts.Clean(ControlShortcutIds);
        HomeWidgetIds = HomeWidgets.Clean(HomeWidgetIds);
        DockHidden = (DockHidden ?? []).Where(p => p is { Length: > 0 and <= 40 }).Distinct().Take(30).ToList();
        WaterGoal = Math.Clamp(WaterGoal, 1, 30);
        if (!Enum.IsDefined(Shape)) Shape = d.Shape;
        if (!Enum.IsDefined(IdleLayout)) IdleLayout = d.IdleLayout;
        if (!Enum.IsDefined(IdleStyle)) IdleStyle = d.IdleStyle;
        if (!Enum.IsDefined(MessageFinish)) MessageFinish = d.MessageFinish;
        if (!Enum.IsDefined(MessageAnimation)) MessageAnimation = d.MessageAnimation;
        MessageText = IslandText.OneLine(MessageText, IslandText.MessageMaxLength);
        GreetingName = IslandText.OneLine(GreetingName, IslandText.NameMaxLength);
        MessageColor = Values.Valid(MessageColor, d.MessageColor);
        MessageSeconds = Math.Clamp(MessageSeconds, 2, 30);
        if (!Enum.IsDefined(EdgeLightStyle)) EdgeLightStyle = d.EdgeLightStyle;
        if (!Enum.IsDefined(EdgeLightSpeed)) EdgeLightSpeed = d.EdgeLightSpeed;
        if (!Enum.IsDefined(EdgeLightWhen)) EdgeLightWhen = d.EdgeLightWhen;
        if (!Enum.IsDefined(Presence)) Presence = d.Presence;
        EdgeLightColor = Values.Valid(EdgeLightColor, d.EdgeLightColor);
        EdgeLightIntensity = Math.Clamp(EdgeLightIntensity, 10, 100);
        MusicBarColor = string.IsNullOrEmpty(MusicBarColor) ? "" : Values.Valid(MusicBarColor, "");
        return this;
    }

    /// <summary>
    /// Brings settings written by an older version up to date, once. 0.16: borders and outlines
    /// off (the new minimal default; the color and thickness are kept, so turning the border
    /// back on restores the old look), and the old default shortcut set replaced by the new one.
    /// Returns true when something changed.
    /// </summary>
    public bool Migrate()
    {
        if (SettingsVersion >= CurrentVersion)
        {
            return false;
        }
        if (SettingsVersion < 2)
        {
            (Theme ??= ThemePresets.Default()).BorderEnabled = false;
            Outlines = false;
            if (ControlShortcutIds is { } ids && ids.SequenceEqual(ControlShortcuts.OldDefault))
            {
                ControlShortcutIds = [.. ControlShortcuts.Default];
            }
        }
        if (SettingsVersion < 3)
        {
            // 0.17: the notch look, with time and battery in the corners.
            Shape = IslandShape.Notch;
            IdleLayout = IdleLayout.Corners;
        }
        if (SettingsVersion < 4)
        {
            // 0.17.1: Settings keeps only the choices people use. Everything it no longer shows goes
            // back to its default, so nothing hidden keeps changing how IslandX behaves.
            ResetHiddenOptions();
        }
        if (SettingsVersion < 5 && string.Equals(Theme?.Name, "Glossy", StringComparison.OrdinalIgnoreCase))
        {
            // 0.18.1: Glossy redone (gloss light); 0.18.0's flat version becomes the new one.
            Theme = ThemePresets.Find("Glossy")!;
        }
        if (SettingsVersion < 6)
        {
            AllowDrag = true; // 0.29: anywhere on the screen. Before, Settings on Windows didn't have it and it was off.
        }
        SettingsVersion = CurrentVersion;
        return true;
    }

    /// <summary>
    /// Puts every option Settings doesn't show (since 0.17.1) back to its default. A built-in theme
    /// becomes its current version; the user's own theme is kept as it is. Also kept: modules on
    /// or off, shortcuts, name, city, message, display, focus lengths and the user's data.
    /// </summary>
    public void ResetHiddenOptions()
    {
        var d = new IslandSettings();
        Theme = ThemePresets.Find(Theme?.Name) ?? Theme ?? ThemePresets.Default();
        Outlines = d.Outlines;
        Anchor = d.Anchor;
        OffsetX = d.OffsetX;
        OffsetY = d.OffsetY;
        AllowDrag = d.AllowDrag;
        Place = d.Place;
        DraggedTo = d.DraggedTo;
        Trigger = d.Trigger;
        HoverDelayMs = d.HoverDelayMs;
        CollapseDelayMs = d.CollapseDelayMs;
        AnimationSpeed = d.AnimationSpeed;
        Bounce = d.Bounce;
        AnimationIntensity = d.AnimationIntensity;
        AnimationFrameStep = d.AnimationFrameStep;
        Motion = d.Motion;
        DashboardEnabled = d.DashboardEnabled;
        ControlsEnabled = d.ControlsEnabled;
        ControlsRadios = d.ControlsRadios;
        DockHidden = [];
        SystemMonitorEnabled = d.SystemMonitorEnabled;
        MusicWaveform = d.MusicWaveform;
        MusicFromBrowsers = d.MusicFromBrowsers;
        MusicBarColor = d.MusicBarColor;
        ChargingAnimation = d.ChargingAnimation;
        BatteryInPanel = d.BatteryInPanel;
        BatteryCompact = d.BatteryCompact;
        BatteryLowPercent = d.BatteryLowPercent;
        BatteryCriticalPercent = d.BatteryCriticalPercent;
        NotificationSeconds = d.NotificationSeconds;
        NotificationHistory = d.NotificationHistory;
        NotificationsQuietWithFocus = d.NotificationsQuietWithFocus;
        CalendarReminderMinutes = d.CalendarReminderMinutes;
        TimerMinutes = d.TimerMinutes;
        FocusRounds = d.FocusRounds;
        FocusAutoStart = d.FocusAutoStart;
        WaterGoal = d.WaterGoal;
        ScreenTimeLimitMinutes = d.ScreenTimeLimitMinutes;
        IdleStyle = d.IdleStyle;
        IdleLayout = d.IdleLayout;
        Presence = d.Presence;
        EdgeLightStyle = d.EdgeLightStyle;
        EdgeLightColor = d.EdgeLightColor;
        EdgeLightIntensity = d.EdgeLightIntensity;
        EdgeLightSpeed = d.EdgeLightSpeed;
        EdgeLightWhen = d.EdgeLightWhen;
        AutoHide = d.AutoHide;
        AutoHideDelaySeconds = d.AutoHideDelaySeconds;
        AutoHideOpacity = d.AutoHideOpacity;
        UpdatesAutoInstall = d.UpdatesAutoInstall;
        UpdateChannel = d.UpdateChannel;
    }

    /// <summary>"Valorant" or " C:\Games\valorant.EXE " both become "valorant.exe".</summary>
    public static List<string> NormalizeAppNames(IEnumerable<string?>? names) =>
        (names ?? [])
            .Select(n => WindowsPath.FileName((n ?? "").Trim().Trim('"')).ToLowerInvariant())
            .Where(n => n.Length is > 0 and <= 260)
            .Select(n => n.EndsWith(".exe", StringComparison.Ordinal) ? n : n + ".exe")
            .Distinct()
            .Take(200)
            .ToList();

    /// <summary>Canonical text for a valid shortcut; "" (off) for anything else.</summary>
    static string NormalizeHotkey(string? text) => Hotkey.TryParse(text, out var hk) ? hk.ToString() : "";
}
