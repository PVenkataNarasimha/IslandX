using System.IO;
using System.Text.Json;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>The dashboard's arranged Home, dock choices, water and the Message page.</summary>
public partial class IslandWindow
{
    WaterDay _water = new();
    bool _homeWired;

    static string WaterPath => Path.Combine(SettingsStore.DefaultDirectory, "water.json");

    /// <summary>From ApplyDashboard: wires the events once, then shows the saved choices.</summary>
    void ApplyHome()
    {
        var d = View.Dashboard;
        if (!_homeWired)
        {
            _homeWired = true;
            _water = LoadWater();
            d.HomeWidgetsChanged += ids => SettingsEdit?.Invoke(s => s.HomeWidgetIds = ids);
            d.MessageEdit += edit => SettingsEdit?.Invoke(edit);
            d.WeatherEdit += edit => SettingsEdit?.Invoke(edit);
            d.MessageFlash += () =>
            {
                Collapse(restoreFocus: true); // The message shows on the closed island.
                FlashMessage();
            };
            d.WaterAdd += () => AddWater(1);
            d.WaterRemove += () => AddWater(-1);
            d.FocusAddMinutes += m =>
            {
                _focus.AddTime(TimeSpan.FromMinutes(m));
                ArmFocus();
                d.SetFocus(_focus, DateTimeOffset.Now);
            };
            d.TimerPresetChosen += m =>
            {
                SettingsEdit?.Invoke(s => s.TimerMinutes = m);
                if (_focus.Mode == FocusMode.Timer)
                {
                    _focus.SetMode(FocusMode.Timer, TimeSpan.FromMinutes(m));
                    ArmFocus();
                }
            };
            d.MediaPrevious += () => _ = _media.PreviousAsync();
            d.MediaNext += () => _ = _media.NextAsync();
            d.MediaSeek += f => _ = _media.SeekAsync(f);
        }
        d.SetHomeLayout(_s.HomeWidgetIds);
        d.SetMessage(_s);
        d.SetTimerMinutes(_s.TimerMinutes);
        d.SetWater(_water.Today(DateOnly.FromDateTime(DateTime.Now)), _s.WaterGoal);
    }

    public void AddWater(int step)
    {
        _water.Add(DateOnly.FromDateTime(DateTime.Now), step);
        View.Dashboard.SetWater(_water.Today(DateOnly.FromDateTime(DateTime.Now)), _s.WaterGoal);
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            File.WriteAllText(WaterPath, JsonSerializer.Serialize(_water));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogMessage?.Invoke("Water: couldn't save: " + e.Message);
        }
    }

    static WaterDay LoadWater()
    {
        try
        {
            return File.Exists(WaterPath) ? JsonSerializer.Deserialize<WaterDay>(File.ReadAllText(WaterPath)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }
}

/// <summary>Screen time over the week and the daily limit.</summary>
public partial class IslandWindow
{
    ScreenTimeWeek _week = new();
    DateOnly? _limitAlerted;

    static string WeekPath => Path.Combine(SettingsStore.DefaultDirectory, "screentime-week.json");

    void LoadWeek() => _week = Load<ScreenTimeWeek>(WeekPath) ?? new ScreenTimeWeek();

    /// <summary>After screen time moved on: keeps today's total in the week and tells once a day when the limit is passed.</summary>
    void TrackWeek(bool save)
    {
        if (_screen.Date == default)
        {
            return;
        }
        _week.Record(_screen.Date, _screen.TotalSeconds);
        if (save)
        {
            Save(WeekPath, _week);
        }
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_s.ScreenTimeEnabled && ScreenTimeLimit.ShouldAlert(_s.ScreenTimeLimitMinutes, _screen.Date == today ? _screen.TotalSeconds : 0, today, _limitAlerted))
        {
            _limitAlerted = today;
            PushActivity(new IslandActivity
            {
                Kind = "screenlimit",
                Priority = 2,
                Title = "Screen time limit",
                Value = ScreenTimeDay.Format(_screen.TotalSeconds) + " today",
                Glyph = "",
                Duration = TimeSpan.FromSeconds(5),
            });
        }
    }

    // The distracting apps' daily limit

    DateTime? _appLimitReminded;

    bool AppLimitOn => _s.ScreenTimeEnabled && _s.DistractingLimitMinutes > 0 && (_s.DistractingApps.Count > 0 || _s.DistractingSites.Count > 0);

    // Distracting websites: the browser tab's title, read when a window comes to the front and every 15 s.

    string? _siteNow;
    DateTime _siteSince;

    bool SitesWatched => _s.ScreenTimeEnabled && _s.DistractingSites.Count > 0;

    /// <summary>Counts the site in front up to now and looks again at what the window in front shows.</summary>
    void TrackSite(IntPtr fg)
    {
        var now = DateTime.Now;
        FlushSite(now);
        if (fg != IntPtr.Zero && ForegroundWatcher.IsOwnWindow(fg))
        {
            return; // IslandX's own windows: the browser behind is still "in front".
        }
        string? site = SitesWatched && !_locked && fg != IntPtr.Zero
            ? SiteMatch.Find(ForegroundWatcher.ProcessName(fg), ForegroundWatcher.Title(fg), _s.DistractingSites)
            : null;
        bool arrived = site is not null && site != _siteNow;
        (_siteNow, _siteSince) = (site, now);
        if (arrived)
        {
            CheckDistraction(fg); // A tab switch inside the browser: the same nudge as an app.
        }
    }

    void FlushSite(DateTime now)
    {
        if (_siteNow is { } site)
        {
            _screen.AddSite(site, _siteSince, now);
            _siteSince = now;
        }
    }

    /// <summary>
    /// After an app came to the front, and every 15 s while the limit is on: reminds while a distracting
    /// app is in front past the day's budget. Waits while the island is hidden (also at start-up,
    /// before it shows), so a reminder nobody saw doesn't hold back the next one.
    /// </summary>
    void CheckAppLimit()
    {
        if (!AppLimitOn || _locked || !IsVisible || _screenApp is not { } app)
        {
            return;
        }
        var now = DateTime.Now;
        double used = AppLimit.Used(_screen, DateOnly.FromDateTime(now), _s.DistractingApps, _s.DistractingSites);
        bool inFront = _siteNow is not null || _s.DistractingApps.Contains(app.Key);
        if (!AppLimit.ShouldRemind(_s.DistractingLimitMinutes, inFront, used, now, _appLimitReminded))
        {
            return;
        }
        _appLimitReminded = now;
        PushActivity(new IslandActivity
        {
            Kind = "applimit",
            Priority = 2,
            Title = "Daily limit reached",
            Value = $"{ScreenTimeDay.Format(used)} of {ScreenTimeDay.Format(_s.DistractingLimitMinutes * 60.0)}",
            Glyph = "",
            Tone = ActivityTone.Bad,
            Duration = TimeSpan.FromSeconds(5),
            DismissOnOpen = true,
        });
    }

    void ClearWeek()
    {
        _week = new();
        if (File.Exists(WeekPath))
        {
            Save(WeekPath, _week);
        }
    }
}
