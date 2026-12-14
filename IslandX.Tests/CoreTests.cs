using System.Text.Json;
using System.Globalization;
using IslandX.Core;

namespace IslandX.Tests;

public class SpringTests
{
    [Theory]
    [InlineData(60)]
    [InlineData(144)]
    public void SettlesExactlyOnTarget_AtAnyRefreshRate(int hz)
    {
        var s = new Spring { Response = 0.46, Damping = 0.8 };
        s.Snap(128);
        s.Target = 400;
        int frames = 0;
        while (Spring.Advance(1.0 / hz, s))
        {
            Assert.True(++frames < hz * 5, "spring never settled");
        }
        Assert.Equal(400, s.Value);
        Assert.True(s.IsSettled);
        Assert.False(Spring.Advance(1.0 / hz, s)); // Idle: no more frames.
    }

    [Fact]
    public void LongStall_DoesNotJump()
    {
        var s = new Spring();
        s.Snap(0);
        s.Target = 100;
        Spring.Advance(5.0, s); // Clamped to one 1/30 s frame.
        Assert.InRange(s.Value, 0, 50);
    }
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "IslandX.Tests." + Guid.NewGuid());

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

public class SettingsTests
{
    [Fact]
    public void Normalize_ClampsOutOfRangeAndRepairsColors()
    {
        var s = new IslandSettings
        {
            Anchor = (Anchor)42,
            Monitor = " ",
            AnimationSpeed = double.NaN,
            Theme = new IslandTheme
            {
                CompactWidth = 5,
                ExpandedHeight = 10_000,
                BackgroundColor = "red",
                BackgroundOpacity = 0,
                GradientAngle = -90,
                FontScale = double.PositiveInfinity,
                Name = "  ",
            },
        }.Normalize();

        Assert.Equal(Anchor.Center, s.Anchor);
        Assert.Equal(IslandSettings.PrimaryMonitor, s.Monitor);
        Assert.Equal(1.0, s.AnimationSpeed);
        Assert.Equal(60, s.Theme.CompactWidth);
        Assert.Equal(600, s.Theme.ExpandedHeight);
        Assert.Equal(new IslandTheme().BackgroundColor, s.Theme.BackgroundColor);
        Assert.Equal(10, s.Theme.BackgroundOpacity); // Never fully transparent: it must still take clicks.
        Assert.Equal(270, s.Theme.GradientAngle);
        Assert.Equal(1.0, s.Theme.FontScale);
        Assert.Equal(IslandTheme.CustomName, s.Theme.Name);
    }

    [Fact]
    public void MissingTheme_InFile_GetsDefault()
    {
        using var dir = new TempDir();
        System.IO.File.WriteAllText(dir.File("settings.json"), $"{{ \"Theme\": null, \"OffsetY\": 20, \"SettingsVersion\": {IslandSettings.CurrentVersion} }}");
        var loaded = new SettingsStore(dir.File("settings.json")).Load();
        Assert.Null(loaded.Error);
        Assert.Equal(20, loaded.Settings.OffsetY);
        Assert.Equal(ThemePresets.DefaultName, loaded.Settings.Theme.Name);
    }

    [Fact]
    public void Store_RoundTrips_AndReportsBadFileWithoutTouchingIt()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.File("settings.json"));
        Assert.False(store.Load().FileExists);

        var saved = new IslandSettings { SettingsVersion = IslandSettings.CurrentVersion, Anchor = Anchor.Right, Motion = MotionPreference.Off };
        saved.Theme.ExpandedWidth = 500;
        saved.Theme.TextColor = "#FF112233";
        store.Save(saved);
        var loaded = store.Load();
        Assert.Null(loaded.Error);
        Assert.Equal(Anchor.Right, loaded.Settings.Anchor);
        Assert.Equal(MotionPreference.Off, loaded.Settings.Motion);
        Assert.Equal(500, loaded.Settings.Theme.ExpandedWidth);
        Assert.Equal("#FF112233", loaded.Settings.Theme.TextColor);

        System.IO.File.WriteAllText(store.FilePath, "{ \"Anchor\": \"Sideways\" ");
        var bad = store.Load();
        Assert.NotNull(bad.Error);
        Assert.Equal(new IslandSettings().Anchor, bad.Settings.Anchor);
        Assert.Equal("{ \"Anchor\": \"Sideways\" ", System.IO.File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Clone_IsDeep()
    {
        var a = new IslandSettings();
        var b = IslandJson.Clone(a);
        b.Theme.CompactWidth = 300;
        Assert.Equal(128, a.Theme.CompactWidth);
    }
}

public class ThemeTests
{
    [Fact]
    public void GlassSheen_IsOffForOldThemes_AndClamped()
    {
        // A theme saved before GlassSheen existed must look the same as before.
        var old = JsonSerializer.Deserialize<IslandTheme>("{\"Name\":\"Mine\",\"BackgroundColor\":\"#FF101010\"}", IslandJson.Options)!;
        Assert.Equal(0, old.GlassSheen);
        Assert.Equal(25, ThemePresets.Default().GlassSheen);
        Assert.Equal(25, new IslandSettings().Theme.GlassSheen);
        Assert.Equal(100, new IslandTheme { GlassSheen = 500 }.Normalize().GlassSheen);
    }

    [Fact]
    public void Presets_AreAllValid_AndDistinct()
    {
        var presets = ThemePresets.All();
        Assert.Equal(11, presets.Count);
        Assert.Contains(presets, p => p.Name == "Glossy" && p.GlossLight > 0 && p.BackgroundOpacity == 100); // Lit, not see-through.
        Assert.All(presets.Where(p => p.Name != "Glossy"), p => Assert.Equal(0, p.GlossLight));
        Assert.Contains(presets, p => p.Name == "Liquid Glass" && p.BackgroundOpacity < 100); // The see-through one.
        // One size and shape for all, so switching theme never moves anything.
        Assert.Single(presets.Select(p => (p.CompactWidth, p.CompactHeight, p.ExpandedWidth, p.ExpandedHeight, p.ExpandedCornerRadius)).Distinct());
        Assert.Equal(presets.Count, presets.Select(p => p.Name).Distinct().Count());
        foreach (var p in presets)
        {
            // Normalize must change nothing: catches a typo or out-of-range value in a preset.
            string before = JsonSerializer.Serialize(p, IslandJson.Options);
            Assert.Equal(before, JsonSerializer.Serialize(IslandJson.Clone(p).Normalize(), IslandJson.Options));
        }
    }

    [Fact]
    public void MacThemes_HaveTrafficLights_AndOneIsLight()
    {
        var dark = ThemePresets.Find("macOS Dark")!;
        var light = ThemePresets.Find("macOS Light")!;
        Assert.True(dark.TrafficLights && light.TrafficLights);
        Assert.False(dark.IsLight());
        Assert.True(light.IsLight());
        Assert.All(ThemePresets.All().Where(p => !p.Name.StartsWith("macOS")), p => Assert.False(p.TrafficLights));
        // Old themes keep Windows buttons.
        Assert.False(JsonSerializer.Deserialize<IslandTheme>("{\"Name\":\"Mine\"}", IslandJson.Options)!.TrafficLights);
    }

    [Theory]
    [InlineData("#FF000000", false)]
    [InlineData("#FFEDEFF4", true)]
    [InlineData("#80FFFFFF", true)] // Alpha ignored.
    [InlineData("not a color", false)] // Falls back to the dark default.
    public void IsLight_ReadsBackgroundBrightness(string color, bool light) =>
        Assert.Equal(light, new IslandTheme { BackgroundColor = color }.IsLight());

    [Fact]
    public void Library_SavesListsAndDeletes()
    {
        using var dir = new TempDir();
        var lib = new ThemeLibrary(dir.Path);
        Assert.Empty(lib.LoadAll());

        var theme = ThemePresets.All()[4];
        theme.Name = "My: neon?"; // Characters that aren't allowed in file names.
        lib.Save(theme);
        lib.Save(new IslandTheme { Name = "Another" });
        Assert.Equal(["Another", "My: neon?"], lib.LoadAll().Select(t => t.Name));

        lib.Delete("My: neon?");
        Assert.Equal(["Another"], lib.LoadAll().Select(t => t.Name));
    }

    [Fact]
    public void Library_SkipsBrokenFiles()
    {
        using var dir = new TempDir();
        System.IO.File.WriteAllText(dir.File("broken.json"), "not json");
        new ThemeLibrary(dir.Path).Save(new IslandTheme { Name = "Good" });
        Assert.Equal(["Good"], new ThemeLibrary(dir.Path).LoadAll().Select(t => t.Name));
    }

    [Fact]
    public void Import_ValidatesAndClamps()
    {
        using var dir = new TempDir();
        string path = dir.File("t.json");
        System.IO.File.WriteAllText(path, "{ \"Name\": \"Mine\", \"GlowSize\": 9999, \"AccentColor\": \"javascript:\" }");
        var theme = ThemeLibrary.Read(path);
        Assert.Equal("Mine", theme.Name);
        Assert.Equal(40, theme.GlowSize);
        Assert.Equal(new IslandTheme().AccentColor, theme.AccentColor);

        System.IO.File.WriteAllText(path, "[1, 2, 3]");
        Assert.Throws<InvalidDataException>(() => ThemeLibrary.Read(path));

        System.IO.File.WriteAllText(path, new string(' ', 70 * 1024));
        Assert.Throws<InvalidDataException>(() => ThemeLibrary.Read(path));

        Assert.Throws<InvalidDataException>(() => ThemeLibrary.Read(dir.File("missing.json")));
    }

    [Fact]
    public void Export_ThenImport_RoundTrips()
    {
        using var dir = new TempDir();
        var neon = ThemePresets.All()[4];
        ThemeLibrary.Export(neon, dir.File("neon.json"));
        var back = ThemeLibrary.Read(dir.File("neon.json"));
        Assert.Equal(JsonSerializer.Serialize(neon, IslandJson.Options), JsonSerializer.Serialize(back, IslandJson.Options));
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+I", "Ctrl+Alt+I")]
    [InlineData(" alt + ctrl + i ", "Ctrl+Alt+I")] // Any order and case; canonical output.
    [InlineData("Win+Shift+F12", "Shift+Win+F12")]
    [InlineData("Control+Space", "Ctrl+Space")]
    [InlineData("ctrl+7", "Ctrl+7")]
    public void Parses_AndFormatsCanonically(string text, string expected)
    {
        Assert.True(Hotkey.TryParse(text, out var hk));
        Assert.Equal(expected, hk.ToString());
        Assert.True(Hotkey.TryParse(hk.ToString(), out var again));
        Assert.Equal(hk, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("I")]              // No modifier: would steal a normal key.
    [InlineData("Ctrl+Alt")]       // No key.
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+A+B")]       // Two keys.
    [InlineData("Ctrl+Enter")]     // Unsupported key.
    public void Rejects_Invalid(string? text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void VirtualKeys_MatchWin32()
    {
        Assert.True(Hotkey.TryParse("Ctrl+Alt+I", out var hk));
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt, hk.Modifiers);
        Assert.Equal(0x49, hk.VirtualKey); // VK 'I'
        Assert.True(Hotkey.TryParse("Ctrl+F1", out hk));
        Assert.Equal(0x70, hk.VirtualKey); // VK_F1
    }
}

public class Phase3SettingsTests
{
    [Fact]
    public void ExcludedApps_AreNormalized()
    {
        var names = IslandSettings.NormalizeAppNames(["Valorant", @" C:\Games\GTA5.EXE ", "\"obs64.exe\"", "valorant.exe", "", "   ", null]);
        Assert.Equal(["valorant.exe", "gta5.exe", "obs64.exe"], names);
    }

    [Fact]
    public void Normalize_HandlesNewSettings()
    {
        var s = new IslandSettings
        {
            ExcludedApps = null!,
            ToggleHotkey = "nonsense",
            VisibilityHotkey = "shift+ctrl+h",
            CaptureHotkey = "alt+ctrl+q",
            AnimationIntensity = 500,
            AutoHideOpacity = 0,      // Invisible would also mean unclickable.
            AutoHideDelaySeconds = -3,
            AnimationFrameStep = 9,
        }.Normalize();
        Assert.Equal(3, s.AnimationFrameStep);
        Assert.Equal(0, new IslandSettings().AnimationFrameStep); // Automatic by default.
        Assert.Empty(s.ExcludedApps);
        Assert.Equal("", s.ToggleHotkey);               // Invalid: off.
        Assert.Equal("Ctrl+Shift+H", s.VisibilityHotkey);
        Assert.Equal("Ctrl+Alt+Q", s.CaptureHotkey);
        Assert.Equal("Ctrl+Alt+N", new IslandSettings().Normalize().CaptureHotkey);
        Assert.Equal(100, s.AnimationIntensity);
        Assert.Equal(5, s.AutoHideOpacity);
        Assert.Equal(1, s.AutoHideDelaySeconds);
    }
}

public class MediaTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Timeline_AdvancesOnlyWhilePlaying_AndClamps()
    {
        var playing = new MediaTimeline(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(200), T0, Playing: true);
        Assert.Equal(TimeSpan.FromSeconds(40), playing.At(T0.AddSeconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(200), playing.At(T0.AddHours(1)));    // Never past the end.
        Assert.Equal(0.2, playing.Fraction(T0.AddSeconds(10)), 6);

        var paused = playing with { Playing = false };
        Assert.Equal(TimeSpan.FromSeconds(30), paused.At(T0.AddSeconds(10)));

        var doubled = playing with { Rate = 2 };
        Assert.Equal(TimeSpan.FromSeconds(50), doubled.At(T0.AddSeconds(10)));

        var neverStamped = playing with { Updated = default };                  // Some players leave it at 1601.
        Assert.Equal(TimeSpan.FromSeconds(30), neverStamped.At(T0));

        var live = new MediaTimeline(TimeSpan.FromSeconds(30), TimeSpan.Zero, T0, true); // No duration (a stream).
        Assert.Equal(0, live.Fraction(T0.AddSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(35), live.At(T0.AddSeconds(5)));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(7, "0:07")]
    [InlineData(187, "3:07")]
    [InlineData(3729, "1:02:09")]
    [InlineData(-5, "0:00")]
    public void Format(int seconds, string expected) => Assert.Equal(expected, MediaTimeline.Format(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("Chrome", "Google Chrome")]
    [InlineData("308046B0AF4A39CB", "")]                                     // Firefox: a hash.
    [InlineData(@"C:\Program Files\foo\winamp.exe", "Winamp")]
    [InlineData("Contoso.CoolPlayer_abc123!App", "CoolPlayer")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void FriendlyAppNames(string? id, string expected) => Assert.Equal(expected, MediaApps.FriendlyName(id));

    [Fact]
    public void MusicSettings_DefaultOn() =>
        Assert.True(new IslandSettings().MusicEnabled && new IslandSettings().MusicWaveform && new IslandSettings().MusicShowOnTrackChange);
}

public class BatteryTests
{
    static BatteryState OnBattery(int percent) => new(true, false, false, false, percent, -1);

    [Theory]
    [InlineData(50, 0)]
    [InlineData(20, 1)]
    [InlineData(11, 1)]
    [InlineData(10, 2)]
    [InlineData(-1, 0)] // Unknown level: no warning.
    public void LowLevel(int percent, int expected) => Assert.Equal(expected, OnBattery(percent).LowLevel(20, 10));

    [Fact]
    public void PluggedInOrNoBattery_IsNeverLow()
    {
        Assert.Equal(0, (OnBattery(5) with { AcOnline = true }).LowLevel(20, 10));
        Assert.Equal(0, BatteryState.None.LowLevel(20, 10));
    }

    [Fact]
    public void StatusText()
    {
        Assert.Equal("AC power", BatteryState.None.StatusText);
        Assert.Equal("Charging", (OnBattery(40) with { AcOnline = true, Charging = true }).StatusText);
        Assert.Equal("Fully charged", (OnBattery(100) with { AcOnline = true }).StatusText);
        Assert.Equal("Plugged in", (OnBattery(80) with { AcOnline = true }).StatusText);
        Assert.Equal("2 h 5 min left", (OnBattery(80) with { SecondsLeft = 7500 }).StatusText);
        Assert.Equal("42 min left", (OnBattery(30) with { SecondsLeft = 2520 }).StatusText);
        Assert.Equal("Battery saver", (OnBattery(30) with { Saver = true }).StatusText);
    }

    [Fact]
    public void Settings_CriticalNeverAboveLow()
    {
        var s = new IslandSettings { BatteryLowPercent = 15, BatteryCriticalPercent = 40, BatteryCompact = (BatteryCompactStyle)9 }.Normalize();
        Assert.Equal(15, s.BatteryCriticalPercent);
        Assert.Equal(BatteryCompactStyle.Dot, s.BatteryCompact);
        Assert.Equal(5, new IslandSettings { BatteryLowPercent = 0 }.Normalize().BatteryLowPercent);
    }
}

public class ActivityQueueTests
{
    static IslandActivity A(string kind, int priority, string title = "") => new() { Kind = kind, Priority = priority, Title = title };

    [Fact]
    public void FirstShowsAtOnce_SameKindReplacesInPlace()
    {
        var q = new ActivityQueue();
        Assert.True(q.Push(A("power", 2, "Charging"), 0, islandOpen: false));
        Assert.True(q.Push(A("power", 2, "On battery"), 10, false));
        Assert.Equal("On battery", q.Current!.Title);
        Assert.Equal(0, q.WaitingCount);
    }

    [Fact]
    public void HigherPriorityInterrupts_AndTheOtherResumes()
    {
        var q = new ActivityQueue();
        q.Push(A("power", 2), 0, false);
        Assert.True(q.Push(A("battery", 4), 10, false));
        Assert.Equal("battery", q.Current!.Kind);
        Assert.Equal("power", q.Next(20)!.Kind);
        Assert.Null(q.Next(30));
    }

    [Fact]
    public void LowerPriorityWaits_StaleOnesAreDropped()
    {
        var q = new ActivityQueue();
        q.Push(A("battery", 4), 0, false);
        Assert.False(q.Push(A("power", 2), 0, false));
        Assert.Null(q.Next(ActivityQueue.MaxWaitMs + 1)); // Waited too long.
    }

    [Fact]
    public void OpenIsland_QueuesAndPauses_WithoutReplayingTheEffect()
    {
        var q = new ActivityQueue();
        q.Push(A("power", 2) with { ChargingEffect = true }, 0, false);
        q.Pause(5);
        Assert.Null(q.Current);
        Assert.False(q.Push(A("other", 1), 6, islandOpen: true));
        var resumed = q.Next(10)!;
        Assert.Equal("power", resumed.Kind);
        Assert.False(resumed.ChargingEffect);
        Assert.Equal("other", q.Next(20)!.Kind);
    }

    [Fact]
    public void EqualPriority_OldestFirst()
    {
        var q = new ActivityQueue();
        q.Push(A("x", 3), 0, true);
        q.Push(A("y", 3), 1, true);
        Assert.Equal("x", q.Next(2)!.Kind);
    }
}

public class SystemStatsTests
{
    [Fact]
    public void Cpu_FromSystemTimes()
    {
        // Kernel includes idle: 100 ticks total (kernel 60 + user 40), 25 of them idle.
        Assert.Equal(75, SystemStats.CpuPercent(0, 0, 0, 25, 60, 40)!.Value, 6);
        Assert.Null(SystemStats.CpuPercent(5, 5, 5, 5, 5, 5)); // No time passed.
    }

    [Fact]
    public void Gpu_SumsProcessesPerEngine_TakesTheBusiest()
    {
        var engines = new[]
        {
            ("pid_1_luid_0x0_0x1A_phys_0_eng_0_engtype_3D", 20.0),
            ("pid_2_luid_0x0_0x1A_phys_0_eng_0_engtype_3D", 15.0),
            ("pid_2_luid_0x0_0x1A_phys_0_eng_3_engtype_VideoDecode", 30.0),
            ("pid_3_luid_0x0_0x2B_phys_0_eng_0_engtype_3D", 10.0),          // Another adapter.
            ("garbage", 99.0),
            ("pid_4_luid_0x0_0x1A_phys_0_eng_0_engtype_3D", double.NaN),
        };
        Assert.Equal(35, SystemStats.GpuPercent(engines), 6);
        Assert.Equal(0, SystemStats.GpuPercent([]));
        Assert.Equal(100, SystemStats.GpuPercent([("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 70.0), ("pid_2_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 70.0)]));
    }

    [Fact]
    public void Formats()
    {
        Assert.Equal("–", SystemStats.FormatRate(null));
        Assert.Equal("0 B/s", SystemStats.FormatRate(0));
        Assert.Equal("999 B/s", SystemStats.FormatRate(999));
        Assert.Equal((1.0).ToString("0.#") + " KB/s", SystemStats.FormatRate(1024));
        Assert.Equal("820 KB/s", SystemStats.FormatRate(820 * 1024));
        Assert.Equal((12.5).ToString("0.#") + " MB/s", SystemStats.FormatRate(12.5 * 1024 * 1024));
        Assert.Equal("42%", SystemStats.FormatPercent(41.6));
        Assert.Equal("–", SystemStats.FormatPercent(null));
    }
}

public class FocusTimerTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Countdown_PausesAndResumes()
    {
        var f = new FocusTimer();
        f.SetMode(FocusMode.Timer, TimeSpan.FromMinutes(10));
        Assert.False(f.HasStarted);
        f.Start(T0);
        Assert.Equal(TimeSpan.FromMinutes(7), f.Shown(T0.AddMinutes(3)));
        f.Pause(T0.AddMinutes(3));
        Assert.Equal(TimeSpan.FromMinutes(7), f.Shown(T0.AddHours(1)));   // Paused: frozen.
        Assert.Null(f.Remaining(T0.AddHours(1)));
        f.Start(T0.AddHours(1));
        Assert.Equal(TimeSpan.FromMinutes(7), f.Remaining(T0.AddHours(1)));
        Assert.True(f.IsDone(T0.AddHours(1).AddMinutes(7)));
        Assert.Equal(TimeSpan.Zero, f.Shown(T0.AddDays(1)));               // Never negative.
        f.Finish(T0.AddDays(1), TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5));
        Assert.False(f.IsRunning);
    }

    [Fact]
    public void Pomodoro_AlternatesFocusAndBreak()
    {
        var f = new FocusTimer();
        f.SetMode(FocusMode.Pomodoro, TimeSpan.FromMinutes(25));
        f.Start(T0);
        f.Finish(T0.AddMinutes(25), TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5));
        Assert.True(f.OnBreak);
        Assert.True(f.IsRunning);                                          // The break starts by itself.
        Assert.Equal(TimeSpan.FromMinutes(5), f.Shown(T0.AddMinutes(25)));
        f.Finish(T0.AddMinutes(30), TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5));
        Assert.False(f.OnBreak);
    }

    [Fact]
    public void Stopwatch_CountsUp()
    {
        var f = new FocusTimer();
        f.SetMode(FocusMode.Stopwatch, TimeSpan.FromMinutes(1));
        f.Start(T0);
        Assert.Equal(TimeSpan.FromMinutes(90), f.Shown(T0.AddMinutes(90)));
        Assert.False(f.IsDone(T0.AddDays(1)));
        Assert.Equal("1:30:00", FocusTimer.Format(f.Shown(T0.AddMinutes(90))));
        Assert.Equal("18:38", FocusTimer.Format(TimeSpan.FromSeconds(18 * 60 + 38)));
    }
}

public class ScreenTimeTests
{
    [Fact]
    public void SplitsAcrossHours()
    {
        var day = new ScreenTimeDay();
        var start = new DateTime(2026, 12, 7, 9, 40, 0);
        day.Add("code.exe", "Visual Studio Code", @"C:\code.exe", start, start.AddMinutes(30));
        Assert.Equal(1800, day.TotalSeconds, 6);
        Assert.Equal(1200, day.Hours[9], 6);
        Assert.Equal(600, day.Hours[10], 6);
        Assert.Equal("30m", ScreenTimeDay.Format(day.TotalSeconds));
        Assert.Equal("4h 24m", ScreenTimeDay.Format(4 * 3600 + 24 * 60));
    }

    [Fact]
    public void NewDay_StartsOver_AndCountsFromMidnight()
    {
        var day = new ScreenTimeDay();
        day.Add("a.exe", "A", "", new DateTime(2026, 12, 7, 20, 0, 0), new DateTime(2026, 12, 7, 21, 0, 0));
        day.Add("b.exe", "B", "", new DateTime(2026, 12, 7, 23, 50, 0), new DateTime(2026, 12, 8, 0, 10, 0));
        Assert.Equal(new DateOnly(2026, 12, 8), day.Date);
        Assert.False(day.Apps.ContainsKey("a.exe"));
        Assert.Equal(600, day.TotalSeconds, 6);
        Assert.Equal("B", day.Top(1).Single().Name);
    }
}

public class ClipboardAndNotesTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void History_DedupesAndCaps()
    {
        var h = new ClipboardHistory();
        Assert.False(h.Add("   ", T0));
        Assert.False(h.Add(null, T0));
        h.Add("one", T0);
        h.Add("two", T0);
        h.Add("one", T0.AddMinutes(1));
        Assert.Equal(["one", "two"], h.Items.Select(i => i.Text));
        for (int i = 0; i < 40; i++)
        {
            h.Add($"x{i}", T0);
        }
        Assert.Equal(ClipboardHistory.MaxItems, h.Items.Count);
        h.Add(new string('a', ClipboardHistory.MaxLength + 10), T0);
        Assert.Equal(ClipboardHistory.MaxLength, h.Items[0].Text.Length);
    }

    [Theory]
    [InlineData(10, "now")]
    [InlineData(4 * 60, "4m")]
    [InlineData(23 * 3600, "23h")]
    [InlineData(3 * 86400, "3d")]
    public void Ago(int seconds, string expected) => Assert.Equal(expected, ClipboardHistory.Ago(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Preview_IsOneLine() => Assert.Equal("Studio hours: Mo…", ClipboardHistory.Preview("Studio  hours:\r\n Mon-Fri", 16));

    [Fact]
    public void NoteSummary_CountsChecklist()
    {
        var s = NoteSummary.Of("Launch checklist\n[x] logo\n- [X] site\n[ ] video\n[ ] post\n[ ] email");
        Assert.Equal(("Launch checklist", 2, 5), (s.Title, s.Done, s.Total));
        Assert.Equal("Empty note", NoteSummary.Of("  \n").Title);
        Assert.Equal("buy milk", NoteSummary.Of("[ ] buy milk").Title);
    }

    [Fact]
    public void NotesFile_IsCapped()
    {
        var f = new NotesFile { Notes = [.. Enumerable.Range(0, 300).Select(_ => new Note { Text = null! })] }.Normalize();
        Assert.Equal(NotesFile.MaxNotes, f.Notes.Count);
        Assert.All(f.Notes, n => Assert.Equal("", n.Text));
    }

    [Fact]
    public void WeatherCodes_AreDescribed()
    {
        Assert.Equal(WeatherKind.Clear, WeatherCodes.Kind(0));
        Assert.Equal(WeatherKind.Rain, WeatherCodes.Kind(63));
        Assert.Equal(WeatherKind.Storm, WeatherCodes.Kind(95));
        Assert.Equal("Snow showers", WeatherCodes.Describe(85));
    }

    [Fact]
    public void Phase6Settings_PrivacyDefaults_AndClamps()
    {
        var d = new IslandSettings();
        Assert.False(d.ClipboardHistoryEnabled); // Opt-in.
        Assert.False(d.WeatherEnabled);          // Opt-in: uses the internet.
        var s = new IslandSettings { FocusMinutes = 0, TimerMinutes = 9999, WeatherCity = null! }.Normalize();
        Assert.Equal((1, 600, ""), (s.FocusMinutes, s.TimerMinutes, s.WeatherCity));
    }
}

public class CalendarEventTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 7, 14, 0, 0, TimeSpan.Zero);

    static CalendarEvent At(DateTimeOffset start, bool allDay = false) => new("Standup", start, TimeSpan.FromMinutes(30), allDay, "");

    [Fact]
    public void When_DescribesTheStart()
    {
        Assert.Equal("All day", At(Now, allDay: true).When(Now));
        Assert.Equal("Now", At(Now.AddMinutes(-10)).When(Now));
        Assert.Equal("In 25 min", At(Now.AddMinutes(24.5)).When(Now));
        Assert.Equal(Now.AddHours(3).ToLocalTime().ToString("t"), At(Now.AddHours(3)).When(Now));
        Assert.Equal(Now.AddHours(-2).ToLocalTime().ToString("t"), At(Now.AddHours(-2)).When(Now)); // Over: its time.
    }
}

public class ClockTests
{
    [Fact]
    public void Time_FollowsTheChosenFormat()
    {
        var at = new DateTime(2026, 12, 7, 15, 5, 0);
        Assert.Equal("15:05", Clock.Time(at, ClockFormat.TwentyFourHour, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("3:05 PM", Clock.Time(at, ClockFormat.TwelveHour, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("9:05 AM", Clock.Time(at.AddHours(-6), ClockFormat.TwelveHour, CultureInfo.GetCultureInfo("de-DE"))); // No AM/PM words in German.
        Assert.Equal(at.ToString("t", CultureInfo.GetCultureInfo("en-GB")), Clock.Time(at, ClockFormat.Windows, CultureInfo.GetCultureInfo("en-GB")));
    }
}

public class NotificationHistoryTests
{
    static NotificationRecord N(string app, string title, int minute) =>
        new(app, title, "", new DateTimeOffset(2026, 12, 7, 10, minute, 0, TimeSpan.Zero));

    [Fact]
    public void Add_KeepsNewestFirst_CapsAndCountsUnread()
    {
        var h = new NotificationHistory();
        for (int i = 0; i < NotificationHistory.Max + 5; i++)
        {
            h.Add(N("Mail", $"m{i}", i % 60));
        }
        Assert.Equal(NotificationHistory.Max, h.Items.Count);
        Assert.Equal($"m{NotificationHistory.Max + 4}", h.Items[0].Title);
        Assert.Equal(NotificationHistory.Max, h.Unread); // Never more unread than kept.
        h.MarkRead();
        Assert.Equal(0, h.Unread);
    }

    [Fact]
    public void Add_ShownOnTheIsland_LeavesNoUnreadDot()
    {
        // A banner the user saw is read; only one held back (quiet, full screen) leaves the dot.
        var h = new NotificationHistory();
        h.Add(N("Mail", "seen", 1), unread: false);
        Assert.Equal(0, h.Unread);
        h.Add(N("Mail", "quiet", 2));
        Assert.Equal(1, h.Unread);
        Assert.Equal(2, h.Items.Count);
    }

    [Fact]
    public void Groups_ByApp_NewestAppFirst_AndRemoveApp()
    {
        var h = new NotificationHistory();
        h.Add(N("Teams", "a", 1));
        h.Add(N("Mail", "b", 2));
        h.Add(N("teams", "c", 3)); // Same app, other case.
        var groups = h.Groups();
        Assert.Equal(2, groups.Count);
        Assert.Equal(["c", "a"], groups[0].Select(n => n.Title));
        h.RemoveApp(" TEAMS ");
        Assert.Single(h.Items);
        Assert.Equal(1, h.Unread);
    }

    [Fact]
    public void IsMuted_IgnoresCaseAndSpaces_NeverMutesUnknownApp()
    {
        Assert.True(NotificationHistory.IsMuted(["WhatsApp"], " whatsapp"));
        Assert.False(NotificationHistory.IsMuted(["WhatsApp"], "Mail"));
        Assert.False(NotificationHistory.IsMuted([""], ""));
    }

    [Fact]
    public void Settings_ClampSeconds_AndCleanMutedApps()
    {
        var s = new IslandSettings { NotificationSeconds = 99, NotificationMutedApps = [" Mail ", "mail", "", null!] }.Normalize();
        Assert.Equal(30, s.NotificationSeconds);
        Assert.Equal(["Mail"], s.NotificationMutedApps);
        Assert.True(new IslandSettings().NotificationsQuietWithFocus);
        Assert.Equal(IdleStyle.Clock, new IslandSettings().IdleStyle); // Never an empty pill by default.
        Assert.Equal(("9:55", "PM"), Clock.Split("9:55 PM"));
        Assert.Equal(("21:55", ""), Clock.Split("21:55"));
        Assert.Equal(("9:55", "上午"), Clock.Split("上午 9:55"));
        // Shortcut ids: unknown and repeated ones dropped, order kept; none saved means the defaults.
        Assert.Equal(["vpn", "airplane"], ControlShortcuts.Clean(["vpn", "nope", "airplane", "vpn"]));
        Assert.Equal(ControlShortcuts.Default, new IslandSettings().Normalize().ControlShortcutIds);
        Assert.All(ControlShortcuts.Default, id => Assert.NotNull(ControlShortcuts.Find(id)));
        Assert.False(new IslandSettings().NotificationsQuiet);
    }
}

public class CalendarGridTests
{
    static readonly TimeSpan Offset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 7));
    static CalendarEvent At(string subject, int day, int hour, double hours, bool allDay = false) =>
        new(subject, new DateTimeOffset(2026, 12, day, hour, 0, 0, Offset), TimeSpan.FromHours(hours), allDay, "");

    [Fact]
    public void Ranges_ForDayWeekMonth()
    {
        var mon = new DateOnly(2026, 12, 7); // A Monday.
        Assert.Equal((mon, 1), CalendarGrid.Range(CalendarView.Day, mon, DayOfWeek.Monday));
        Assert.Equal((new DateOnly(2026, 12, 6), 7), CalendarGrid.Range(CalendarView.Week, new DateOnly(2026, 12, 9), DayOfWeek.Sunday));
        Assert.Equal((new DateOnly(2026, 11, 30), 42), CalendarGrid.Range(CalendarView.Month, new DateOnly(2026, 12, 20), DayOfWeek.Monday));
        Assert.Equal(new DateOnly(2027, 1, 1), CalendarGrid.Step(CalendarView.Month, new DateOnly(2026, 12, 31), 1));
        Assert.Equal(new DateOnly(2026, 11, 30), CalendarGrid.Step(CalendarView.Week, mon, -1));
    }

    [Fact]
    public void IsOn_EndIsExclusive_AndSpansDays()
    {
        Assert.True(At("late", 7, 23, 2).IsOn(new DateOnly(2026, 12, 8)));
        Assert.False(At("to midnight", 7, 22, 2).IsOn(new DateOnly(2026, 12, 8)));
        Assert.True(At("all day", 7, 0, 24, allDay: true).IsOn(new DateOnly(2026, 12, 7)));
        Assert.False(At("all day", 7, 0, 24, allDay: true).IsOn(new DateOnly(2026, 12, 8)));
    }

    [Fact]
    public void NextReminder_SkipsAllDayStartedAndShown()
    {
        var now = new DateTimeOffset(2026, 12, 7, 9, 0, 0, Offset);
        var events = new[] { At("all day", 7, 0, 24, true), At("started", 7, 8, 2), At("standup", 7, 10, 0.5), At("lunch", 7, 12, 1) };
        var next = CalendarGrid.NextReminder(events, now, TimeSpan.FromMinutes(10), new HashSet<string>());
        Assert.Equal("standup", next!.Value.Event.Subject);
        Assert.Equal(now.AddMinutes(50), next.Value.At);
        next = CalendarGrid.NextReminder(events, now, TimeSpan.FromHours(4), new HashSet<string> { events[2].Key });
        Assert.Equal("lunch", next!.Value.Event.Subject);
        Assert.Equal(now, next.Value.At); // Already inside the lead time: at once.
    }

    [Fact]
    public void Countdown_FromLeadUntilShortlyAfterStart_UpcomingFirst()
    {
        var lead = TimeSpan.FromMinutes(10);
        var standup = At("standup", 7, 10, 0.5);
        var events = new[] { At("all day", 7, 0, 24, true), At("started", 7, 8, 2), standup };
        var ten = new DateTimeOffset(2026, 12, 7, 10, 0, 0, Offset);
        Assert.Null(CalendarGrid.Countdown(events, ten.AddMinutes(-11), lead)); // Too early; "started" began long ago.
        Assert.Equal(standup, CalendarGrid.Countdown(events, ten.AddMinutes(-10), lead));
        Assert.Equal(standup, CalendarGrid.Countdown(events, ten.AddMinutes(1), lead));
        Assert.Null(CalendarGrid.Countdown(events, ten + CalendarGrid.CountdownAfterStart, lead));

        var next = At("next", 7, 10, 1);
        var justStarted = new CalendarEvent("just started", ten.AddMinutes(-1), TimeSpan.FromHours(1), false, "");
        Assert.Equal(next, CalendarGrid.Countdown([justStarted, next], ten.AddSeconds(-30), lead)); // Upcoming wins.
        var short1 = new CalendarEvent("one minute", ten, TimeSpan.FromMinutes(1), false, "");
        Assert.Null(CalendarGrid.Countdown([short1], ten.AddMinutes(1), lead)); // Ended.
    }
}

public class FocusGuardTests
{
    static readonly string[] Distracting = ["discord.exe", "youtube.exe"];
    static readonly DateTimeOffset T0 = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Nudges_OnlyForListedAppsWhileFocusing()
    {
        var g = new FocusGuard();
        Assert.False(g.OnForeground("code.exe", Distracting, focusing: true, T0));
        Assert.False(g.OnForeground("discord.exe", Distracting, focusing: false, T0)); // A break, or paused.
        Assert.False(g.OnForeground("", Distracting, focusing: true, T0)); // An elevated app: no name.
        Assert.Equal(0, g.Distractions);
        Assert.True(g.OnForeground("Discord.exe", Distracting, focusing: true, T0));
        Assert.Equal(1, g.Distractions);
    }

    [Fact]
    public void CountsEverySwitch_NudgesOncePerCooldown()
    {
        var g = new FocusGuard();
        Assert.True(g.OnForeground("discord.exe", Distracting, true, T0));
        Assert.False(g.OnForeground("youtube.exe", Distracting, true, T0.AddSeconds(30)));
        Assert.True(g.OnForeground("discord.exe", Distracting, true, T0 + FocusGuard.Cooldown));
        Assert.Equal(3, g.Distractions);
        g.Reset();
        Assert.Equal(0, g.Distractions);
        Assert.True(g.OnForeground("discord.exe", Distracting, true, T0 + FocusGuard.Cooldown)); // Reset clears the cooldown.
    }

    [Fact]
    public void Summary_Words() =>
        Assert.Equal(["No distractions", "1 distraction", "4 distractions"], new[] { 0, 1, 4 }.Select(FocusGuard.Summary));

    [Fact]
    public void DistractingApps_AreNormalized()
    {
        var s = new IslandSettings { DistractingApps = [" Discord ", "C:\\Apps\\YouTube.exe", "", "discord.exe"] }.Normalize();
        Assert.Equal(["discord.exe", "youtube.exe"], s.DistractingApps);
        Assert.True(new IslandSettings().NotificationsQuietDuringFocus);
    }
}

public class AppLimitTests
{
    static readonly DateTime Noon = new(2026, 3, 10, 12, 0, 0);
    static readonly string[] Apps = ["discord.exe", "youtube.exe"];

    static ScreenTimeDay Day()
    {
        var day = new ScreenTimeDay();
        day.Add("discord.exe", "Discord", "", Noon.AddMinutes(-40), Noon.AddMinutes(-20));
        day.Add("code.exe", "Visual Studio Code", "", Noon.AddMinutes(-20), Noon.AddMinutes(-10));
        day.Add("youtube.exe", "YouTube", "", Noon.AddMinutes(-10), Noon);
        return day;
    }

    [Fact]
    public void Used_SumsOnlyTheListedAppsOfToday()
    {
        var today = DateOnly.FromDateTime(Noon);
        Assert.Equal(30 * 60, AppLimit.Used(Day(), today, Apps), 3);
        Assert.Equal(30 * 60, AppLimit.Used(Day(), today, ["discord.exe", "youtube.exe", "discord.exe"]), 3); // Counted once.
        Assert.Equal(0, AppLimit.Used(Day(), today.AddDays(1), Apps)); // Yesterday's file.
        Assert.Equal(0, AppLimit.Used(Day(), today, ["slack.exe"]));
    }

    [Fact]
    public void ShouldRemind_OnlyPastTheLimitWithADistractionInFront()
    {
        Assert.True(AppLimit.ShouldRemind(30, true, 30 * 60, Noon, null));
        Assert.False(AppLimit.ShouldRemind(30, true, 29 * 60, Noon, null)); // Budget left.
        Assert.False(AppLimit.ShouldRemind(30, false, 45 * 60, Noon, null)); // Not a distracting app or site.
        Assert.False(AppLimit.ShouldRemind(0, true, 45 * 60, Noon, null)); // No limit.
    }

    [Fact]
    public void ShouldRemind_WaitsForTheCooldown()
    {
        var last = Noon.AddMinutes(-4);
        Assert.False(AppLimit.ShouldRemind(30, true, 45 * 60, Noon, last));
        Assert.True(AppLimit.ShouldRemind(30, true, 45 * 60, last + AppLimit.Cooldown, last));
        Assert.True(AppLimit.ShouldRemind(30, true, 45 * 60, Noon, Noon.AddHours(1))); // The clock went back.
    }

    [Fact]
    public void Limit_IsClampedAndOffByDefault()
    {
        Assert.Equal(0, new IslandSettings().DistractingLimitMinutes);
        Assert.Equal(24 * 60, new IslandSettings { DistractingLimitMinutes = 99999 }.Normalize().DistractingLimitMinutes);
        Assert.Equal(0, new IslandSettings { DistractingLimitMinutes = -5 }.Normalize().DistractingLimitMinutes);
    }
}

public class WellbeingTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    static readonly TimeSpan Eye = TimeSpan.FromMinutes(20), Stretch = TimeSpan.FromMinutes(60);

    /// <summary>Ticks every 15 s with the given idle time; returns what came due and when.</summary>
    static List<(BreakKind Kind, TimeSpan At)> Run(BreakTracker b, TimeSpan from, TimeSpan to, Func<TimeSpan, TimeSpan>? idle = null, TimeSpan? eye = null, TimeSpan? stretch = null)
    {
        var due = new List<(BreakKind, TimeSpan)>();
        for (var t = from; t <= to; t += TimeSpan.FromSeconds(15))
        {
            if (b.Update(T0 + t, idle?.Invoke(t) ?? TimeSpan.Zero, false, eye ?? Eye, stretch ?? Stretch) is { } k)
            {
                due.Add((k, t));
            }
        }
        return due;
    }

    [Fact]
    public void UnbrokenUse_EyeEvery20_StretchAt60()
    {
        var due = Run(new BreakTracker(), TimeSpan.Zero, TimeSpan.FromMinutes(61));
        Assert.Equal(
        [
            (BreakKind.Eye, TimeSpan.FromMinutes(20)),
            (BreakKind.Eye, TimeSpan.FromMinutes(40)),
            (BreakKind.Stretch, TimeSpan.FromMinutes(60)), // Not an eye break as well.
        ], due);
    }

    [Fact]
    public void TimeAway_StartsTheCountOver()
    {
        // Away from 15:00 to 17:00 (idle reaches 2 min): the eye count restarts, the stretch count doesn't.
        static TimeSpan Idle(TimeSpan t) => t >= TimeSpan.FromMinutes(15) && t < TimeSpan.FromMinutes(17) ? t - TimeSpan.FromMinutes(15) : TimeSpan.Zero;
        var due = Run(new BreakTracker(), TimeSpan.Zero, TimeSpan.FromMinutes(40), Idle);
        Assert.Equal([(BreakKind.Eye, TimeSpan.FromMinutes(36) + TimeSpan.FromSeconds(45))], due);

        // Locked (away) resets everything.
        var b = new BreakTracker();
        Assert.Null(b.Update(T0, TimeSpan.Zero, false, Eye, Stretch));
        Assert.Null(b.Update(T0.AddMinutes(19), TimeSpan.Zero, true, Eye, Stretch));
        Assert.Null(b.Update(T0.AddMinutes(21), TimeSpan.Zero, false, Eye, Stretch));
        Assert.Equal(BreakKind.Eye, b.Update(T0.AddMinutes(39), TimeSpan.Zero, false, Eye, Stretch));
    }

    [Fact]
    public void ZeroInterval_TurnsThatReminderOff()
    {
        Assert.Empty(Run(new BreakTracker(), TimeSpan.Zero, TimeSpan.FromHours(2), eye: TimeSpan.Zero, stretch: TimeSpan.Zero));
        Assert.All(Run(new BreakTracker(), TimeSpan.Zero, TimeSpan.FromHours(2), eye: TimeSpan.Zero), d => Assert.Equal(BreakKind.Stretch, d.Kind));
    }

    [Fact]
    public void TodayLog_CountsRounds_NewDayStartsOver()
    {
        var day = new DateOnly(2026, 12, 10);
        var log = new TodayLog();
        log.AddFocusRound(day, TimeSpan.FromMinutes(25));
        log.AddFocusRound(day, TimeSpan.FromMinutes(26));
        log.SummaryShown = true;
        Assert.Equal((2, 51, true), (log.FocusRounds, log.FocusMinutes, log.SummaryShown));
        log.For(day.AddDays(1));
        Assert.Equal((0, 0, false), (log.FocusRounds, log.FocusMinutes, log.SummaryShown));
        var tampered = new TodayLog { Date = day, FocusRounds = -5, FocusMinutes = 999_999 }.For(day);
        Assert.Equal((0, 24 * 60), (tampered.FocusRounds, tampered.FocusMinutes));
    }

    [Fact]
    public void Summary_DueOnceFromTheHour()
    {
        Assert.False(DailySummary.IsDue(18, new DateTime(2026, 12, 10, 17, 59, 0), false));
        Assert.True(DailySummary.IsDue(18, new DateTime(2026, 12, 10, 18, 0, 0), false));
        Assert.True(DailySummary.IsDue(18, new DateTime(2026, 12, 10, 22, 30, 0), false)); // PC was off at 18:00.
        Assert.False(DailySummary.IsDue(18, new DateTime(2026, 12, 10, 19, 0, 0), true));
    }

    [Fact]
    public void Summary_Text()
    {
        Assert.Equal("5h 12m screen (Visual Studio Code) · 1h 15m focus · 6/8 water · 2 meetings",
            DailySummary.Compose(5 * 3600 + 12 * 60, "Visual Studio Code", 3, 75, 6, 8, 2));
        Assert.Equal("25m focus · 1 meeting", DailySummary.Compose(30, null, 1, 25, 0, 8, 1));
        Assert.Equal("A quiet day", DailySummary.Compose(0, "Code", 0, 0, 0, 8, null));
        Assert.Equal("12m screen (A very long program nam…)", DailySummary.Compose(720, "A very long program name that goes on", 0, 0, 0, 8, 0));
    }

    [Fact]
    public void Settings_AreClamped()
    {
        var s = new IslandSettings { EyeBreakMinutes = -1, StretchBreakMinutes = 9999, DailySummaryHour = 30 }.Normalize();
        Assert.Equal((0, 240, 23), (s.EyeBreakMinutes, s.StretchBreakMinutes, s.DailySummaryHour));
        var d = new IslandSettings();
        Assert.False(d.BreakReminders);
        Assert.False(d.DailySummary);
        Assert.Equal((20, 60, 18), (d.EyeBreakMinutes, d.StretchBreakMinutes, d.DailySummaryHour));
    }
}

public class MeetingLinkTests
{
    static CalendarEvent Event(string location, string details) =>
        new("Meeting", DateTimeOffset.Now, TimeSpan.FromHours(1), false, location, details);

    [Theory]
    [InlineData("Join: https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc/0?context=x.", "Teams", "https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc/0?context=x")]
    [InlineData("https://us02web.zoom.us/j/123456789?pwd=abc)", "Zoom", "https://us02web.zoom.us/j/123456789?pwd=abc")]
    [InlineData("<https://meet.google.com/abc-defg-hij>", "Meet", "https://meet.google.com/abc-defg-hij")]
    [InlineData("Link: https://acme.webex.com/meet/sam", "Webex", "https://acme.webex.com/meet/sam")]
    public void Finds_KnownServices(string text, string service, string url)
    {
        var link = MeetingLink.Find(text);
        Assert.NotNull(link);
        Assert.Equal(service, link.Service);
        Assert.Equal(new Uri(url), link.Uri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Room 4B")]
    [InlineData("http://meet.google.com/abc-defg-hij")] // Not https.
    [InlineData("https://zoom.us.evil.example/j/1")] // Lookalike host.
    [InlineData("https://notzoom.us/j/1")]
    [InlineData("https://example.com/?u=https://zoom.us/j/1")] // Only the outer link counts... and it isn't a meeting.
    public void Ignores_OtherText(string text) => Assert.Null(MeetingLink.Find(text));

    [Fact]
    public void Location_BeforeNotes()
    {
        var e = Event("https://meet.google.com/aaa-bbbb-ccc", "Or dial in: https://zoom.us/j/1");
        Assert.Equal("Meet", MeetingLink.Find(e)!.Service);
        Assert.Equal("Zoom", MeetingLink.Find(Event("Room 4B", "Or dial in: https://zoom.us/j/1"))!.Service);
    }
}

public class MigrationTests
{
    static string TempFile() => Path.Combine(Path.GetTempPath(), $"islandx-test-{Guid.NewGuid():N}.json");

    [Fact]
    public void Migrate_RefreshesTheOldGlossy_KeepsOtherThemes()
    {
        // 0.18.0 saved Glossy without the gloss light.
        var glossy = new IslandSettings { SettingsVersion = 4, Theme = new IslandTheme { Name = "Glossy", GlassSheen = 85, BackgroundOpacity = 82 } };
        Assert.True(glossy.Migrate());
        Assert.True(glossy.Theme.GlossLight > 0);
        Assert.Equal(100, glossy.Theme.BackgroundOpacity);

        var own = new IslandSettings { SettingsVersion = 4, Theme = new IslandTheme { Name = "Custom", AccentColor = "#FFFF00FF" } };
        own.Migrate();
        Assert.Equal("#FFFF00FF", own.Theme.AccentColor);
        Assert.Equal(0, own.Theme.GlossLight);
    }

    [Fact]
    public void NewSettings_AreBorderFree()
    {
        var s = new IslandSettings().Normalize();
        Assert.False(s.Theme.BorderEnabled);
        Assert.Equal(0, s.Theme.BorderWidth());
        Assert.False(s.Outlines);
        Assert.All(ThemePresets.All(), t => Assert.Equal(0, t.BorderWidth()));
    }

    [Fact]
    public void OldFile_IsMigratedOnce_KeepsColorsAndBacksUp()
    {
        string path = TempFile();
        // Written by 0.15: no SettingsVersion, a 2 px border, the old default shortcuts.
        File.WriteAllText(path, """
            { "Theme": { "Name": "Custom", "BorderColor": "#40FF0000", "BorderThickness": 2, "BackgroundOpacity": 72 },
              "ControlShortcutIds": ["airplane","nightlight","vpn","hotspot","sound","power","batterysaver","snip","taskmgr","settings"] }
            """);
        try
        {
            var loaded = new SettingsStore(path).Load();
            Assert.True(loaded.Migrated);
            var s = loaded.Settings;
            Assert.Equal(IslandSettings.CurrentVersion, s.SettingsVersion);
            Assert.False(s.Theme.BorderEnabled);
            Assert.Equal(0, s.Theme.BorderWidth());
            Assert.Equal("#40FF0000", s.Theme.BorderColor); // Kept for when the border is turned back on.
            Assert.Equal(72, s.Theme.BackgroundOpacity); // The user's own theme is kept.
            Assert.Equal(ControlShortcuts.Default, s.ControlShortcutIds);
            Assert.True(File.Exists(Path.ChangeExtension(path, ".v0.bak.json")));

            new SettingsStore(path).Save(s);
            var again = new SettingsStore(path).Load();
            Assert.False(again.Migrated);
        }
        finally
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".v0.bak.json"));
        }
    }

    [Fact]
    public void Migration_To4_ResetsHiddenOptions_KeepsChoicesAndData()
    {
        var s = new IslandSettings
        {
            SettingsVersion = 3,
            Theme = new IslandTheme { Name = "pure black", CompactWidth = 300, GlowEnabled = true },
            HoverDelayMs = 2500, AnimationSpeed = 3, AutoHide = true, Presence = IslandPresence.Hidden,
            OffsetX = 400, DockHidden = ["Notes"], EdgeLightColor = "#FF0000", BatteryLowPercent = 40,
            // Choices Settings still shows, and the user's own text: kept.
            Shape = IslandShape.Island, MusicEnabled = false, GreetingName = "Sam", WeatherCity = "Pune",
            ToggleHotkey = "Ctrl+Alt+J", ControlShortcutIds = ["vpn"], FocusMinutes = 50, EdgeLight = true,
        };
        Assert.True(s.Migrate());
        var d = new IslandSettings();
        Assert.Equal("Pure Black", s.Theme.Name); // Same built-in theme, matched by name.
        Assert.Equal(ThemePresets.Find("Pure Black")!.CompactWidth, s.Theme.CompactWidth);
        Assert.False(s.Theme.GlowEnabled);
        Assert.Equal(d.HoverDelayMs, s.HoverDelayMs);
        Assert.Equal(d.AnimationSpeed, s.AnimationSpeed);
        Assert.False(s.AutoHide);
        Assert.Equal(IslandPresence.Normal, s.Presence);
        Assert.Equal(0, s.OffsetX);
        Assert.Empty(s.DockHidden);
        Assert.Equal(d.EdgeLightColor, s.EdgeLightColor);
        Assert.Equal(d.BatteryLowPercent, s.BatteryLowPercent);
        Assert.Equal(IslandShape.Island, s.Shape);
        Assert.False(s.MusicEnabled);
        Assert.Equal("Sam", s.GreetingName);
        Assert.Equal("Pune", s.WeatherCity);
        Assert.Equal("Ctrl+Alt+J", s.ToggleHotkey);
        Assert.Equal(["vpn"], s.ControlShortcutIds);
        Assert.Equal(50, s.FocusMinutes);
        Assert.True(s.EdgeLight);

        s.HoverDelayMs = 900;
        Assert.False(s.Migrate()); // Once only.
        Assert.Equal(900, s.HoverDelayMs);
    }

    [Fact]
    public void Migration_KeepsTheUsersOwnTheme_MapsTheOldDefault()
    {
        var s = new IslandSettings { SettingsVersion = 3, Theme = new IslandTheme { Name = "Custom", AccentColor = "#FFFF00FF", BackgroundOpacity = 60 } };
        s.Migrate();
        Assert.Equal("Custom", s.Theme.Name);
        Assert.Equal("#FFFF00FF", s.Theme.AccentColor);
        Assert.Equal(60, s.Theme.BackgroundOpacity);

        var old = new IslandSettings { SettingsVersion = 3, Theme = new IslandTheme { Name = "Midnight Black" } };
        old.Migrate();
        Assert.Equal(ThemePresets.DefaultName, old.Theme.Name);
    }

    [Fact]
    public void Migration_KeepsCustomShortcuts_AndLaterChoices()
    {
        var s = new IslandSettings { ControlShortcutIds = ["vpn", "snip"] };
        Assert.True(s.Migrate());
        Assert.Equal(["vpn", "snip"], s.ControlShortcutIds);
        s.Theme.BorderEnabled = true;
        s.Outlines = true;
        Assert.False(s.Migrate()); // Already current: the user's choice stays.
        Assert.True(s.Theme.BorderEnabled);
        Assert.True(s.Outlines);
    }

    [Fact]
    public void EnabledBorder_WithNoWidth_GetsOne()
    {
        var t = new IslandTheme { BorderEnabled = true, BorderThickness = 0 }.Normalize();
        Assert.Equal(1, t.BorderWidth());
    }
}

public class UpdateTests
{
    static string Asset(string name, long size = 70_000_000, string? digest = null, string host = "github.com") =>
        System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["name"] = name,
            ["size"] = size,
            ["browser_download_url"] = $"https://{host}/o/r/releases/download/x/{name}",
            ["digest"] = digest is null ? null : $"sha256:{digest}",
        });

    static string Release(string tag, bool pre = false, bool draft = false, params string[] assets) =>
        "{" + $"\"tag_name\": \"{tag}\", \"name\": \"IslandX {tag}\", \"body\": \"Notes for {tag}\", \"prerelease\": {(pre ? "true" : "false")}, "
        + $"\"draft\": {(draft ? "true" : "false")}, \"published_at\": \"2026-12-07T10:00:00Z\", "
        + $"\"html_url\": \"https://github.com/o/r/releases/tag/{tag}\", \"assets\": [{string.Join(",", assets)}]" + "}";

    static string Pkg(string v) => Asset($"IslandX-{v}.msix");

    [Theory]
    [InlineData("v0.16.1", true, "0.16.1.0")]
    [InlineData("0.16.1", true, "0.16.1.0")]
    [InlineData("v1.2.3.0", true, "1.2.3.0")]
    [InlineData("v1.2.3.4", false, "0.0.0.0")]
    [InlineData("v1.2", false, "0.0.0.0")]
    [InlineData("latest", false, "0.0.0.0")]
    [InlineData("v1.2.3-beta", false, "0.0.0.0")]
    public void Tags_ParseOnlyPlainVersions(string tag, bool ok, string expected)
    {
        Assert.Equal(ok, Releases.TryParseVersion(tag, out var v));
        Assert.Equal(Version.Parse(expected), v);
    }

    [Fact]
    public void Pick_NewestStable_NoDowngrade_NoPrerelease()
    {
        string json = $"[{Release("v0.18.0", pre: true, assets: Pkg("0.18.0"))},{Release("v0.17.0", assets: Pkg("0.17.0"))},{Release("v0.16.1", assets: Pkg("0.16.1"))},{Release("v0.15.0", assets: Pkg("0.15.0"))}]";
        var all = Releases.Parse(json);
        Assert.Equal(new Version(0, 17, 0, 0), Releases.Pick(all, UpdateChannel.Stable, new Version(0, 16, 0, 0))!.Version);
        Assert.Equal(new Version(0, 18, 0, 0), Releases.Pick(all, UpdateChannel.Preview, new Version(0, 16, 0, 0))!.Version);
        Assert.Null(Releases.Pick(all, UpdateChannel.Stable, new Version(0, 17, 0, 0)));   // Same version: nothing.
        Assert.Null(Releases.Pick(all, UpdateChannel.Stable, new Version(0, 19, 0)));      // Never a downgrade.
        Assert.Equal("0.17.0", Releases.Latest(all, UpdateChannel.Stable)!.VersionText);
    }

    [Fact]
    public void Pick_SkipsDrafts_SourceZips_AndOversizedPackages()
    {
        string json = $"[{Release("v0.20.0", draft: true, assets: Pkg("0.20.0"))},"
            + $"{Release("v0.19.0", assets: Asset("Source code.zip"))},"
            + $"{Release("v0.18.0", assets: Asset("IslandX-0.18.0.msix", size: Releases.MaxPackageBytes + 1))},"
            + $"{Release("v0.17.0", assets: Asset("IslandX-0.17.0.msix", host: "evil.example.com"))},"
            + $"{Release("v0.16.5", assets: Pkg("0.16.5"))}]";
        var all = Releases.Parse(json);
        Assert.DoesNotContain(all, r => r.Version.Minor == 20);
        Assert.Empty(all.Single(r => r.Version.Minor == 17).Assets); // Untrusted host dropped.
        Assert.Equal("0.16.5", Releases.Pick(all, UpdateChannel.Stable, new Version(0, 16, 0))!.VersionText);
    }

    [Fact]
    public void Assets_DigestAndChecksumFile()
    {
        string hash = new('a', 64);
        var r = Releases.Parse(Release("v1.0.0", assets: [Asset("IslandX-1.0.0.msix", digest: hash), Asset("IslandX-1.0.0.msix.sha256", size: 100)])).Single();
        Assert.Equal(hash, r.Package!.Sha256);
        Assert.NotNull(r.Checksum);
        Assert.Equal(hash, Releases.ParseSha256($"{hash.ToUpperInvariant()}  IslandX-1.0.0.msix\n"));
        Assert.Null(Releases.ParseSha256("not a hash"));
    }

    [Theory]
    [InlineData("https://github.com/o/r/releases/download/v1/x.msix", true)]
    [InlineData("https://objects.githubusercontent.com/abc", true)]
    [InlineData("https://release-assets.githubusercontent.com/abc", true)]
    [InlineData("http://github.com/o/r", false)]
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("https://notgithubusercontent.com/x", false)]
    [InlineData("file:///C:/x.msix", false)]
    public void OnlyGitHubHttps(string url, bool trusted) => Assert.Equal(trusted, Releases.IsTrustedUrl(url));

    [Fact]
    public void MalformedJson_Throws_EmptyListOk()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => Releases.Parse("{ not json"));
        Assert.Empty(Releases.Parse("[]"));
    }

    [Fact]
    public void Config_RejectsOddNames()
    {
        Assert.True(new UpdateConfig("PVenkataNarasimha", "IslandX").IsValid);
        Assert.False(new UpdateConfig("", "IslandX").IsValid);
        Assert.False(new UpdateConfig("a/b", "IslandX").IsValid);
        Assert.Contains("/repos/o/r/releases", new UpdateConfig("o", "r").ReleasesApi);
    }

    [Fact]
    public void State_RecordsVersionChanges_AndCapsHistory()
    {
        var s = new UpdateState();
        var now = DateTimeOffset.Now;
        Assert.False(s.NoteRunning("0.16.0", now)); // First run: nothing to record.
        Assert.False(s.NoteRunning("0.16.0", now));
        Assert.True(s.NoteRunning("0.16.1", now));
        Assert.Equal("Installed (was 0.16.0)", s.History[0].Result);
        for (int i = 0; i < 40; i++)
        {
            s.Add(new UpdateHistoryEntry(now, "x", "y"));
        }
        Assert.Equal(30, s.History.Count);
    }

    [Fact]
    public void UpdateSettings_Defaults()
    {
        var s = new IslandSettings { UpdateChannel = (UpdateChannel)7 }.Normalize();
        Assert.True(s.UpdatesAutoCheck);
        Assert.True(s.UpdatesAutoDownload);
        Assert.False(s.UpdatesAutoInstall);
        Assert.Equal(UpdateChannel.Stable, s.UpdateChannel);
    }
}

public class LiveActivityTests
{
    [Theory]
    [InlineData(7, "", "Good morning!")]
    [InlineData(7, "Alex", "Good morning, Alex!")]
    [InlineData(14, " Sam ", "Good afternoon, Sam!")]
    [InlineData(19, "Ira", "Good evening, Ira!")]
    [InlineData(23, "", "Good night!")]
    [InlineData(2, "", "Good night!")]
    public void Greeting_FollowsTheHour(int hour, string name, string expected) =>
        Assert.Equal(expected, IslandText.Greeting(hour, name));

    [Fact]
    public void OneLine_TrimsCutsAndDropsControlCharacters()
    {
        Assert.Equal("Back in 10", IslandText.OneLine("  Back\n in 10\t ", 60).Replace("  ", " "));
        Assert.Equal(60, IslandText.OneLine(new string('x', 200), 60).Length);
        Assert.Equal("", IslandText.OneLine(null, 60));
    }

    [Theory]
    [InlineData("#7FE0C8")]
    [InlineData("#FF8800")]
    [InlineData("#FF7FE0C8")]
    public void PartnerColor_IsAnotherValidColour(string hex)
    {
        string p = IslandText.PartnerColor(hex);
        Assert.True(Values.IsValid(p));
        Assert.Equal(7, p.Length);
        Assert.NotEqual(hex[^6..], p[1..]);
    }

    [Fact]
    public void PartnerColor_OfGreyOrJunk_IsSafe()
    {
        Assert.True(Values.IsValid(IslandText.PartnerColor("#808080")));
        Assert.Equal("#FFFFFF", IslandText.PartnerColor("teal"));
    }

    [Fact]
    public void Normalize_CleansMessageAndShape()
    {
        var s = new IslandSettings
        {
            MessageText = "hi\r\n" + new string('a', 100),
            MessageColor = "nope",
            MessageSeconds = 999,
            Shape = (IslandShape)42,
            IdleLayout = (IdleLayout)9,
            GreetingName = new string('n', 80),
        }.Normalize();
        Assert.Equal(IslandText.MessageMaxLength, s.MessageText.Length);
        Assert.DoesNotContain('\n', s.MessageText);
        Assert.Equal(new IslandSettings().MessageColor, s.MessageColor);
        Assert.Equal(30, s.MessageSeconds);
        Assert.Equal(IslandShape.Notch, s.Shape);
        Assert.Equal(IdleLayout.Corners, s.IdleLayout);
        Assert.Equal(IslandText.NameMaxLength, s.GreetingName.Length);
    }

    [Fact]
    public void Migration_To3_TurnsOnTheNotchOnce()
    {
        var s = new IslandSettings { SettingsVersion = 2, Shape = IslandShape.Island, IdleLayout = IdleLayout.Center };
        Assert.True(s.Migrate());
        Assert.Equal(IslandShape.Notch, s.Shape);
        Assert.Equal(IdleLayout.Corners, s.IdleLayout);
        s.Shape = IslandShape.Island;
        Assert.False(s.Migrate()); // The user's later choice stays.
        Assert.Equal(IslandShape.Island, s.Shape);
    }

    [Fact]
    public void Defaults_CopiedIsOptIn_VolumeAndGreetingOn()
    {
        var s = new IslandSettings();
        Assert.False(s.CopiedActivity);
        Assert.True(s.VolumeActivity);
        Assert.True(s.GreetingEnabled);
        Assert.Equal("", s.GreetingName);
    }

    [Fact]
    public void Queue_DismissOnOpen_IsDroppedWhenTheIslandOpens()
    {
        var q = new ActivityQueue();
        q.Push(new IslandActivity { Kind = "power", Priority = 2 }, 0, false);
        q.Push(new IslandActivity { Kind = "volume", Priority = 1, DismissOnOpen = true }, 0, false); // Waits behind power.
        q.Pause(10);
        Assert.Null(q.Current);
        Assert.Equal("power", q.Next(20)?.Kind); // Power resumes after closing...
        Assert.Null(q.Next(30)); // ...and the volume level is gone.

        q.Push(new IslandActivity { Kind = "message", DismissOnOpen = true }, 40, false);
        q.Pause(50);
        Assert.Null(q.Next(60));
    }
}

public class PhaseBTests
{
    [Theory]
    [InlineData("chrome.exe", true)]
    [InlineData("msedge", true)]
    [InlineData("Brave.exe", true)]
    [InlineData("308046B0AF4A39CB", true)] // Firefox
    [InlineData("Spotify.exe", false)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", false)]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", false)]
    [InlineData("", false)]
    public void IsBrowser_KnowsBrowsers(string id, bool browser) => Assert.Equal(browser, MediaApps.IsBrowser(id));

    [Fact]
    public void Normalize_EdgeLightAndPresence()
    {
        var s = new IslandSettings
        {
            EdgeLightColor = "x",
            EdgeLightIntensity = 0,
            EdgeLightStyle = (EdgeLightStyle)7,
            Presence = (IslandPresence)7,
            MusicBarColor = "red",
        }.Normalize();
        Assert.Equal("#FFFFFF", s.EdgeLightColor);
        Assert.Equal(10, s.EdgeLightIntensity);
        Assert.Equal(EdgeLightStyle.TwinComets, s.EdgeLightStyle);
        Assert.Equal(IslandPresence.Normal, s.Presence);
        Assert.Equal("", s.MusicBarColor);
        Assert.False(new IslandSettings().EdgeLight); // Off until chosen.
        Assert.Equal(EdgeLightWhen.OnEvents, new IslandSettings().EdgeLightWhen);
    }
}

public class HomeTests
{
    [Fact]
    public void Clean_DropsUnknownAndDuplicates_KeepsSixAndNull()
    {
        Assert.Null(HomeWidgets.Clean(null));
        Assert.Equal(["notes", "clock"], HomeWidgets.Clean(["notes", "bogus", "notes", "clock"]));
        Assert.Equal(HomeWidgets.Slots, HomeWidgets.Clean(HomeWidgets.All.Select(w => w.Id))!.Count);
        Assert.All(HomeWidgets.Default, id => Assert.NotNull(HomeWidgets.Find(id)));
    }

    [Fact]
    public void Places_KeepGaps_MoveSwaps_RemoveLeavesAGap()
    {
        // An empty place is kept between widgets, dropped at the end.
        Assert.Equal(["notes", "", "clock"], HomeWidgets.Clean(["notes", "", "clock", "", ""]));
        Assert.Empty(HomeWidgets.Clean(["", "", "", "", "", "", "notes"])!); // Only 6 places, all empty.

        // Drag onto a widget: they swap. Onto an empty place: it moves there.
        List<string> home = ["screen", "notes", "clock"];
        Assert.Equal(["clock", "notes", "screen"], HomeWidgets.Move(home, 0, 2));
        Assert.Equal(["", "notes", "clock", "", "", "screen"], HomeWidgets.Move(home, 0, 5));
        Assert.Equal(home, HomeWidgets.Move(home, 0, 9)); // Off the grid: unchanged.

        // Removing leaves the others where they are; adding fills the chosen or first empty place.
        var removed = HomeWidgets.Remove(home, "notes");
        Assert.Equal(["screen", "", "clock"], removed);
        Assert.Equal(["screen", "water", "clock"], HomeWidgets.Place(removed, "water"));
        Assert.Equal(["screen", "", "clock", "", "water"], HomeWidgets.Place(removed, "water", 4));
        Assert.Equal(2, HomeWidgets.Count(removed));
        List<string> full = ["screen", "notes", "clock", "water", "focus", "system"];
        Assert.Equal(full, HomeWidgets.Place(full, "music")); // Full: unchanged.
    }

    [Fact]
    public void Available_SkipsWidgetsOnHome_AndSearches()
    {
        var onHome = new[] { "notes", "clock" };
        Assert.DoesNotContain(HomeWidgets.Available(onHome, null), w => w.Id is "notes" or "clock");
        Assert.Equal(["water"], HomeWidgets.Available(onHome, "glass").Select(w => w.Id));
        Assert.Empty(HomeWidgets.Available(onHome, "zzz"));
    }

    [Fact]
    public void Water_StartsAtZeroEachDay_AndStaysInRange()
    {
        var w = new WaterDay();
        var d1 = new DateOnly(2026, 12, 8);
        w.Add(d1);
        w.Add(d1);
        Assert.Equal(2, w.Today(d1));
        Assert.Equal(0, w.Today(d1.AddDays(1)));
        w.Add(d1.AddDays(1), -1);
        Assert.Equal(0, w.Today(d1.AddDays(1)));
    }

    [Fact]
    public void Normalize_CleansHomeAndWater()
    {
        var s = new IslandSettings { HomeWidgetIds = ["x", "notes"], DockHidden = ["Music", "Music", ""], WaterGoal = 0 }.Normalize();
        Assert.Equal(["notes"], s.HomeWidgetIds);
        Assert.Equal(["Music"], s.DockHidden);
        Assert.Equal(1, s.WaterGoal);
    }
}

public class PhaseETests
{
    [Fact]
    public void Pomodoro_CountsRounds_AndWrapsAfterTheSet()
    {
        var f = new FocusTimer { Rounds = 2 };
        f.SetMode(FocusMode.Pomodoro, TimeSpan.FromMinutes(25));
        var now = DateTimeOffset.Now;
        Assert.Equal(1, f.Round);
        f.Finish(now, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5)); // To the break.
        Assert.Equal(1, f.Round);
        f.Finish(now, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5)); // Focus 2.
        Assert.Equal(2, f.Round);
        f.Finish(now, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5));
        f.Finish(now, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5)); // New set.
        Assert.Equal(1, f.Round);
    }

    [Fact]
    public void Pomodoro_WaitsWhenAutoStartIsOff()
    {
        var f = new FocusTimer { AutoStartNext = false };
        f.SetMode(FocusMode.Pomodoro, TimeSpan.FromMinutes(25));
        f.Finish(DateTimeOffset.Now, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5));
        Assert.True(f.OnBreak);
        Assert.False(f.IsRunning);
    }

    [Fact]
    public void AddTime_ExtendsCountdownsOnly()
    {
        var f = new FocusTimer();
        f.SetMode(FocusMode.Timer, TimeSpan.FromMinutes(10));
        f.AddTime(TimeSpan.FromMinutes(5));
        Assert.Equal(TimeSpan.FromMinutes(15), f.Length);
        f.SetMode(FocusMode.Stopwatch, TimeSpan.FromMinutes(10));
        f.AddTime(TimeSpan.FromMinutes(5));
        Assert.Equal(TimeSpan.FromMinutes(10), f.Length);
    }

    [Fact]
    public void Week_KeepsSevenDays_OldestFirst()
    {
        var w = new ScreenTimeWeek();
        var today = new DateOnly(2026, 12, 8);
        w.Record(today.AddDays(-9), 100);
        w.Record(today.AddDays(-1), 60);
        w.Record(today, 30);
        var days = w.Last7(today);
        Assert.Equal(7, days.Length);
        Assert.Equal([0, 0, 0, 0, 0, 60, 30], days);
        Assert.DoesNotContain(today.AddDays(-9), w.Days.Keys);
    }

    [Fact]
    public void Limit_AlertsOnceADay()
    {
        var today = new DateOnly(2026, 12, 8);
        Assert.False(ScreenTimeLimit.ShouldAlert(0, 99999, today, null));
        Assert.False(ScreenTimeLimit.ShouldAlert(60, 3599, today, null));
        Assert.True(ScreenTimeLimit.ShouldAlert(60, 3600, today, null));
        Assert.False(ScreenTimeLimit.ShouldAlert(60, 3600, today, today));
        Assert.True(ScreenTimeLimit.ShouldAlert(60, 3600, today, today.AddDays(-1)));
    }
}

public class NoteFormatTests
{
    [Fact]
    public void LinePrefix_AddsReplacesAndRemoves()
    {
        var e = NoteFormat.ToggleLinePrefix("one\ntwo", 0, 7, "[ ] ");
        Assert.Equal("[ ] one\n[ ] two", e.Text);
        e = NoteFormat.ToggleLinePrefix(e.Text, 0, e.Text.Length, "[ ] ");
        Assert.Equal("one\ntwo", e.Text);
        Assert.Equal("a\n# b", NoteFormat.ToggleLinePrefix("a\n• b", 3, 0, "# ").Text);
    }

    [Fact]
    public void Wrap_WrapsUnwrapsAndInsertsPair()
    {
        var e = NoteFormat.Wrap("say hi now", 4, 2, "**");
        Assert.Equal("say **hi** now", e.Text);
        Assert.Equal((6, 2), (e.Start, e.Length));
        Assert.Equal("say hi now", NoteFormat.Wrap(e.Text, e.Start, e.Length, "**").Text);
        e = NoteFormat.Wrap("ab", 1, 0, "_");
        Assert.Equal(("a__b", 2), (e.Text, e.Start));
    }

    [Fact]
    public void Words_And_Summary_IgnoreMarks()
    {
        Assert.Equal(3, NoteFormat.Words("# Plan\n• buy **milk**"));
        Assert.Equal("Plan", NoteSummary.Of("## Plan\n[ ] a").Title);
        Assert.Equal(0, NoteFormat.Words("  "));
    }
}

public class PhaseFTests
{
    static Unit U(string cat, string sym) => Units.Category(cat)!.Units.First(u => u.Symbol == sym);

    [Fact]
    public void Units_ConvertExactly()
    {
        Assert.Equal(1.609344, Units.Convert(1, U("Length", "mi"), U("Length", "km"), "Length"), 9);
        Assert.Equal(212, Units.Convert(100, U("Temperature", "°C"), U("Temperature", "°F"), "Temperature"), 9);
        Assert.Equal(0, Units.Convert(-273.15, U("Temperature", "°C"), U("Temperature", "K"), "Temperature"), 9);
        Assert.Equal(1024, Units.Convert(1, U("Data", "MiB"), U("Data", "KiB"), "Data"), 9);
        Assert.Equal(100, Units.Convert(27.7777777778, U("Speed", "m/s"), U("Speed", "km/h"), "Speed"), 6);
    }

    [Fact]
    public void Units_FormatIsShort()
    {
        Assert.Equal(1.60934.ToString(System.Globalization.CultureInfo.CurrentCulture), Units.Format(1.609344));
        Assert.Equal("212", Units.Format(212.0000000001));
        Assert.Equal("–", Units.Format(double.NaN));
    }

    [Fact]
    public void Weather_ParsesForecast()
    {
        const string json = """
        {"current":{"time":"2026-12-08T10:00","temperature_2m":21.4,"weather_code":2,"is_day":1,"relative_humidity_2m":64,"wind_speed_10m":12.5},
         "hourly":{"time":["2026-12-08T09:00","2026-12-08T10:00","2026-12-08T11:00"],"temperature_2m":[20,21,23],"weather_code":[1,2,3]},
         "daily":{"time":["2026-12-08","2026-12-09"],"weather_code":[2,61],"temperature_2m_max":[25,22],"temperature_2m_min":[15,14],
                  "sunrise":["2026-12-08T06:40"],"sunset":["2026-12-08T17:50"],"uv_index_max":[6.2]}}
        """;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var w = WeatherForecast.Parse(doc.RootElement, false, "Town", DateTimeOffset.Now);
        Assert.Equal(21.4, w.Temperature);
        var d = w.Details!;
        Assert.Equal(64, d.Humidity);
        Assert.Equal("km/h", d.WindUnit);
        Assert.Equal(2, d.Hours.Count); // From the current hour on.
        Assert.Equal(2, d.Days.Count);
        Assert.Equal(new DateTime(2026, 12, 8, 17, 50, 0), d.Sunset);
        Assert.Equal("High", WeatherForecast.UvBand(d.UvMax));
        Assert.True(WeatherForecast.UseFahrenheit(TemperatureUnit.Auto, regionIsMetric: false));
        Assert.False(WeatherForecast.UseFahrenheit(TemperatureUnit.Celsius, regionIsMetric: false));
    }
}

public class NoteReminderTests
{
    static readonly DateTime Now = new(2026, 3, 10, 13, 20, 0);

    [Theory]
    [InlineData("remind 3pm call Ravi", 15, 0, 0, "call Ravi")]
    [InlineData("Remind me at 3:30 pm to call Ravi", 15, 30, 0, "call Ravi")]
    [InlineData("remind 15:45 standup", 15, 45, 0, "standup")]
    [InlineData("remind tomorrow 9am dentist", 9, 0, 1, "dentist")]
    [InlineData("remind 9am gym", 9, 0, 1, "gym")] // 9 has passed today: tomorrow.
    [InlineData("[ ] remind 2 PM - send the report", 14, 0, 0, "send the report")]
    [InlineData("• remind 12am backup", 0, 0, 1, "backup")]
    public void Parse_ClockTimes(string line, int hour, int minute, int days, string text)
    {
        var r = NoteReminder.Parse(line, Now);
        Assert.NotNull(r);
        Assert.Equal(Now.Date.AddDays(days).AddHours(hour).AddMinutes(minute), r.At);
        Assert.Equal(text, r.Text);
    }

    [Theory]
    [InlineData("remind in 20 min tea", 20, "tea")]
    [InlineData("remind me in 2 hours stretch", 120, "stretch")]
    [InlineData("remind in 5m", 5, "Reminder")]
    [InlineData("Remind in 2 Hours stretch", 120, "stretch")]
    [InlineData("remind in 1 H water", 60, "water")]
    public void Parse_RelativeTimes(string line, int minutes, string text)
    {
        var r = NoteReminder.Parse(line, Now);
        Assert.NotNull(r);
        Assert.Equal(Now.AddMinutes(minutes), r.At);
        Assert.Equal(text, r.Text);
    }

    [Theory]
    [InlineData("call Ravi at 3pm")]
    [InlineData("remind 3 people about lunch")]
    [InlineData("reminders: none")]
    [InlineData("remind 13pm nothing")]
    [InlineData("remind 25:00 nothing")]
    [InlineData("[x] remind 3pm done already")]
    [InlineData("remind in 0 min")]
    [InlineData("")]
    public void Parse_IgnoresOtherLines(string line) => Assert.Null(NoteReminder.Parse(line, Now));

    [Fact]
    public void Sync_KeepsKnownTimesAndForgetsRemovedLines()
    {
        var note = new Note { Text = "groceries\nremind in 20 min tea" };
        Assert.True(NoteReminder.Sync(note, Now));
        var at = Assert.Single(note.Reminders).At;
        Assert.Equal(Now.AddMinutes(20), at);

        Assert.False(NoteReminder.Sync(note, Now.AddMinutes(5))); // Same line: the time doesn't move.
        Assert.Equal(at, note.Reminders[0].At);

        note.Text = "groceries";
        Assert.True(NoteReminder.Sync(note, Now));
        Assert.Empty(note.Reminders);
    }

    [Fact]
    public void Due_OnceAndWithTheLinesText()
    {
        var note = new Note { Text = "remind in 20 min tea" };
        NoteReminder.Sync(note, Now);
        Assert.Empty(NoteReminder.Due(note, Now.AddMinutes(19)));
        var (state, text) = Assert.Single(NoteReminder.Due(note, Now.AddMinutes(20)));
        Assert.Equal("tea", text);
        state.Shown = true;
        Assert.Empty(NoteReminder.Due(note, Now.AddMinutes(30)));
    }

    [Fact]
    public void Tasks_AreListedAndToggled()
    {
        const string text = "Shopping\n[ ] milk\n  [x] eggs\nbread";
        Assert.Equal([(1, false, "milk"), (2, true, "eggs")], NoteFormat.Tasks(text));
        Assert.Equal("Shopping\n[x] milk\n  [x] eggs\nbread", NoteFormat.ToggleTask(text, 1));
        Assert.Equal("Shopping\n[ ] milk\n  [ ] eggs\nbread", NoteFormat.ToggleTask(text, 2));
        Assert.Equal("Shopping\n[ ] milk\n  [x] eggs\n[ ] bread", NoteFormat.ToggleTask(text, 3));
        Assert.Equal(text, NoteFormat.ToggleTask(text, 9));
        Assert.Equal(2, NoteFormat.LineAt(text, text.IndexOf("eggs", StringComparison.Ordinal)));
    }

    [Fact]
    public void NotesFile_KeepsRemindersAndDefaultsCaptureSelection()
    {
        var file = new NotesFile { Notes = [new Note { Text = "x", Reminders = null! }] }.Normalize();
        Assert.Empty(file.Notes[0].Reminders);
        Assert.True(new IslandSettings().CaptureSelection);
    }
}

public class SiteLimitTests
{
    static readonly DateTime Noon = new(2026, 3, 10, 12, 0, 0);

    [Theory]
    [InlineData("chrome.exe", "Cats compilation - YouTube - Google Chrome", "youtube")]
    [InlineData("msedge.exe", "Instagram - Personal - Microsoft Edge", "instagram")]
    [InlineData("firefox.exe", "r/aww - reddit", "reddit")]
    public void Find_MatchesTheTabTitleInABrowser(string process, string title, string site) =>
        Assert.Equal(site, SiteMatch.Find(process, title, ["youtube", "instagram", "reddit"]));

    [Theory]
    [InlineData("code.exe", "youtube.cs - Visual Studio Code")] // Not a browser.
    [InlineData("chrome.exe", "MyYouTuber fan page - Google Chrome")] // Part of a word.
    [InlineData("chrome.exe", "Inbox - Gmail - Google Chrome")]
    [InlineData("chrome.exe", "")]
    public void Find_IgnoresEverythingElse(string process, string title) =>
        Assert.Null(SiteMatch.Find(process, title, ["youtube", "instagram"]));

    [Theory]
    [InlineData("Cats compilation - YouTube - Google Chrome")] // Would have matched at " - ".
    [InlineData("Inbox")] // Would have stepped past the end and thrown.
    public void Find_SkipsAnEmptyName(string title) =>
        Assert.Null(SiteMatch.Find("chrome.exe", title, [""]));

    [Fact]
    public void Normalize_TurnsAddressesIntoNames()
    {
        Assert.Equal(["youtube", "instagram", "x.com", "hacker news"],
            SiteMatch.Normalize(["https://www.YouTube.com/feed", " instagram.com ", "x.com", "Hacker News", "youtube", "", null]));
        Assert.Equal(["cnn", "bbc", "ok.ru", "fb.com"], SiteMatch.Normalize(["cnn.com", "https://www.bbc.co.uk/news", "ok.ru", "fb.com"]));
        Assert.Equal(["youtube"], new IslandSettings { DistractingSites = ["YouTube.com"] }.Normalize().DistractingSites);
    }

    [Fact]
    public void Sites_AreCountedApartAndTowardTheBudget()
    {
        var day = new ScreenTimeDay();
        day.Add("chrome.exe", "Chrome", "", Noon.AddMinutes(-30), Noon);
        day.AddSite("youtube", Noon.AddMinutes(-20), Noon);
        Assert.Equal(30 * 60, day.TotalSeconds, 3); // Site time is part of the browser's.
        var today = DateOnly.FromDateTime(Noon);
        Assert.Equal(20 * 60, AppLimit.Used(day, today, [], ["youtube"]), 3);
        Assert.Equal(20 * 60, AppLimit.Used(day, today, ["discord.exe"], ["youtube", "reddit"]), 3);

        day.AddSite("youtube", Noon.AddDays(1).AddMinutes(-5), Noon.AddDays(1)); // A new day starts over.
        Assert.Equal(5 * 60, day.Sites["youtube"], 3);
        Assert.Empty(day.Apps);
    }

    [Fact]
    public void FocusGuard_CountsSitesLikeApps()
    {
        var guard = new FocusGuard();
        Assert.True(guard.OnDistraction(true, focusing: true, DateTimeOffset.Now));
        Assert.False(guard.OnDistraction(false, focusing: true, DateTimeOffset.Now));
        Assert.Equal(1, guard.Distractions);
    }
}

public class SummaryPlusTests
{
    [Theory]
    [InlineData(3 * 3600, 3 * 3600 + 40 * 60, ", 40m less than yesterday")]
    [InlineData(5 * 3600 + 5 * 60, 4 * 3600, ", 1h 5m more than yesterday")]
    [InlineData(3 * 3600, 3 * 3600 + 120, ", like yesterday")]
    [InlineData(3 * 3600, 0, "")] // No yesterday.
    public void VersusYesterday(double today, double yesterday, string expected) =>
        Assert.Equal(expected, DailySummary.VersusYesterday(today, yesterday));

    [Fact]
    public void Compose_ComparesWithYesterday()
    {
        Assert.Equal("3h 0m screen (Code), 40m less than yesterday · 2/8 water",
            DailySummary.Compose(3 * 3600, "Code", 0, 0, 2, 8, null, 3 * 3600 + 40 * 60));
    }

    [Fact]
    public void WeekIsDueOnSundaysOnly()
    {
        var sunday = new DateTime(2026, 12, 13, 19, 0, 0);
        Assert.Equal(DayOfWeek.Sunday, sunday.DayOfWeek);
        Assert.True(DailySummary.IsWeekDue(18, sunday, shownToday: false));
        Assert.False(DailySummary.IsWeekDue(18, sunday, shownToday: true));
        Assert.False(DailySummary.IsWeekDue(20, sunday, shownToday: false));
        Assert.False(DailySummary.IsWeekDue(18, sunday.AddDays(-1), shownToday: false));
    }

    [Fact]
    public void ComposeWeek_TotalsAverageFocusAndBusiestDay()
    {
        var today = new DateOnly(2026, 12, 13); // A Sunday.
        double[] days = [0, 4 * 3600, 6 * 3600, 2 * 3600, 0, 3 * 3600, 5 * 3600]; // Mon..Sun.
        var focus = new Dictionary<DateOnly, int> { [today] = 50, [today.AddDays(-2)] = 25, [today.AddDays(-9)] = 500 };
        string expected = $"20h 0m screen, 4h 0m a day · 1h 15m focus · busiest {today.AddDays(-4).ToString("ddd", System.Globalization.CultureInfo.CurrentCulture)}";
        Assert.Equal(expected, DailySummary.ComposeWeek(days, focus, today));
        Assert.Equal("A quiet week", DailySummary.ComposeWeek(new double[7], new Dictionary<DateOnly, int>(), today));
    }

    [Fact]
    public void TodayLog_KeepsAWeekOfFocus()
    {
        var log = new TodayLog();
        var day = new DateOnly(2026, 12, 1);
        log.AddFocusRound(day, TimeSpan.FromMinutes(25));
        log.AddFocusRound(day, TimeSpan.FromMinutes(25));
        log.AddFocusRound(day.AddDays(3), TimeSpan.FromMinutes(25));
        Assert.Equal(50, log.FocusWeek[day]);
        Assert.Equal(25, log.FocusWeek[day.AddDays(3)]);
        log.For(day.AddDays(8));
        Assert.False(log.FocusWeek.ContainsKey(day)); // Older than a week.
        Assert.True(log.FocusWeek.ContainsKey(day.AddDays(3)));
        Assert.True(new IslandSettings().WeeklySummary);
    }

    [Fact]
    public void TodayLog_SavesAndLoadsTheWeek()
    {
        var log = new TodayLog();
        var day = new DateOnly(2026, 12, 13);
        log.AddFocusRound(day.AddDays(-1), TimeSpan.FromMinutes(25));
        log.AddFocusRound(day, TimeSpan.FromMinutes(50));
        log.For(day).SummaryShown = true;
        string json = System.Text.Json.JsonSerializer.Serialize(log, IslandJson.Options);
        var back = System.Text.Json.JsonSerializer.Deserialize<TodayLog>(json, IslandJson.Options)!;
        Assert.Equal(25, back.FocusWeek[day.AddDays(-1)]);
        Assert.Equal(50, back.FocusWeek[day]);
        Assert.True(back.For(day).SummaryShown);
        Assert.Contains("\"2026-12-13\"", json);
    }
}

public class MorningBriefingTests
{
    static readonly System.Globalization.CultureInfo En = System.Globalization.CultureInfo.GetCultureInfo("en-GB");

    [Fact]
    public void Compose_MeetingsAndWeather()
    {
        var first = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 11, 10, 0, 0)));
        Assert.Equal("3 meetings, first at 10:00 · 28°, partly cloudy", MorningBriefing.Compose(3, first, 27.6, "Partly cloudy", En));
        Assert.Equal("1 meeting, first at 10:00", MorningBriefing.Compose(1, first, null, null, En));
        Assert.Equal("No meetings today · 12°", MorningBriefing.Compose(0, null, 12.2, "", En));
        Assert.Null(MorningBriefing.Compose(null, null, null, null, En)); // Calendar and weather off.
    }

    [Fact]
    public void IsDue_MorningsOnceADay()
    {
        var day = new DateTime(2026, 12, 11);
        Assert.True(MorningBriefing.IsDue(day.AddHours(8), shownToday: false));
        Assert.False(MorningBriefing.IsDue(day.AddHours(8), shownToday: true));
        Assert.False(MorningBriefing.IsDue(day.AddHours(13), shownToday: false));
        Assert.False(MorningBriefing.IsDue(day.AddHours(2), shownToday: false));
        Assert.False(new IslandSettings().MorningBriefing); // Opt-in.

        var log = new TodayLog { Date = DateOnly.FromDateTime(day), BriefingShown = true };
        Assert.False(log.For(DateOnly.FromDateTime(day).AddDays(1)).BriefingShown); // A new day.
    }
}
