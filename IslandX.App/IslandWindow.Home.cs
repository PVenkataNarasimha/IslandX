using System.IO;
using System.Text.Json;
using IslandX.Core;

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
            d.DockHiddenChanged += pages => SettingsEdit?.Invoke(s => s.DockHidden = pages);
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
        }
        d.SetHomeLayout(_s.HomeWidgetIds, _s.DockHidden);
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

    void ClearWeek()
    {
        _week = new();
        if (File.Exists(WeekPath))
        {
            Save(WeekPath, _week);
        }
    }
}
