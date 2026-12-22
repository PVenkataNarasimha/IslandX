using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Pages;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>The day on the island: reminders from notes, breaks, water, the weather and the morning briefing.</summary>
partial class IslandWindow
{
    static readonly string WaterPath = Path.Combine(SettingsStore.DefaultDirectory, "water.json");
    static readonly string TodayPath = Path.Combine(SettingsStore.DefaultDirectory, "today.json");

    readonly BreakTracker _breaks = new();
    readonly WaterDay _water = SafeFile.Read<WaterDay>(WaterPath) ?? new();

    /// <summary>Runs only while a reminder is to come, or breaks, screen time or the summary are on.</summary>
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(15) };

    bool _askingLock, _askingIdle;

    void StartDaily()
    {
        _watch.Tick += (_, _) => Watch();
        _notes.RemindersChanged += UpdateWatch;
        UpdateWatch();
    }

    void UpdateWatch()
    {
        if (!_s.BreakReminders)
        {
            _breaks.Reset();
        }
        _watch.IsEnabled = WatchNeeded;
        ShowReminderIfDue();
    }

    void Watch()
    {
        ShowReminderIfDue();
        ShowBreakIfDue();
        ScreenTick();
        _watch.IsEnabled = WatchNeeded;
    }

    bool WatchNeeded => _s.BreakReminders || _notes.HasReminders || _s.ScreenTimeEnabled || _s.DailySummary;

    // Reminders

    /// <summary>
    /// The next due reminder, on the island, and in the desktop's list of notifications for later. One at a time,
    /// and only when it can be seen: while the island is open or the screen locked, it waits.
    /// </summary>
    async void ShowReminderIfDue()
    {
        bool Free() => _face is Face.Compact or Face.Message && !_isReminder;
        if (_askingLock || !Free() || !_notes.IsReminderDue)
        {
            return;
        }
        _askingLock = true;
        bool locked = await _machine.Desktop.IsLockedAsync();
        _askingLock = false;
        if (locked || !Free() || _notes.TakeDueReminder() is not var (line, text))
        {
            return;
        }
        Say(Icons.Bell, $"Reminder · {ClipboardHistory.Preview(text, 60)}", seconds: 20, click: () => OpenReminder(line));
        _isReminder = _face == Face.Message; // Not when the island is hidden: then the list of notifications has it.
        DesktopSettings.Ding();
        await _machine.Desktop.NotifyAsync("Reminder", text, () => OpenReminder(line));
    }

    void OpenReminder(string line)
    {
        OpenDashboard();
        _dash.ShowPage(DashPage.Notes);
        _dash.NotesView.OpenReminder(line);
    }

    // Breaks

    async void ShowBreakIfDue()
    {
        if (!_s.BreakReminders || _face != Face.Compact || _askingIdle)
        {
            return; // Open: the next look, in a few seconds, finds the same break due.
        }
        _askingIdle = true;
        var idle = await _machine.Desktop.IdleAsync();
        bool away = await _machine.Desktop.IsLockedAsync() || (_focus is { Mode: FocusMode.Pomodoro, OnBreak: true, IsRunning: true }); // That is already a break.
        _askingIdle = false;
        if (idle is not { } still || _face != Face.Compact
            || _breaks.Update(DateTimeOffset.Now, still, away, TimeSpan.FromMinutes(_s.EyeBreakMinutes), TimeSpan.FromMinutes(_s.StretchBreakMinutes)) is not { } due)
        {
            return;
        }
        if (due == BreakKind.Eye)
        {
            Say(Icons.Eye, "Rest your eyes · look far away for 20 s", seconds: 20);
        }
        else
        {
            Say(Icons.Person, $"Time to stretch · {ScreenTimeDay.Format(_s.StretchBreakMinutes * 60.0)} at the screen", seconds: 10);
        }
    }

    // Water

    void AddWater(int glasses)
    {
        _water.Add(DateOnly.FromDateTime(DateTime.Now), glasses);
        SafeFile.Write(WaterPath, _water);
        ShowWater();
    }

    void ShowWater() => _dash.FocusView.SetWater(_water.Today(DateOnly.FromDateTime(DateTime.Now)), _s.WaterGoal);

    // Weather

    WeatherService? _weatherService;
    WeatherNow? _weather;
    string? _weatherError;
    (string City, TemperatureUnit Unit) _weatherFor;
    bool _weatherLoading;

    void ShowWeather() => _dash.SetWeather(_s.WeatherEnabled ? _weather : null, _weatherError);

    void RefreshWeather() => _ = RefreshWeatherAsync();

    /// <summary>Asks for the weather when it is on and older than half an hour, or for another city: when the dashboard opens.</summary>
    async Task RefreshWeatherAsync()
    {
        // Auto: by Ubuntu's region for measurements, which .NET doesn't read.
        var unit = _s.TemperatureUnit != TemperatureUnit.Auto ? _s.TemperatureUnit
            : LinuxRegion.IsMetric(Environment.GetEnvironmentVariable) ? TemperatureUnit.Celsius : TemperatureUnit.Fahrenheit;
        var wanted = (_s.WeatherCity, unit);
        if (!_s.WeatherEnabled || _s.WeatherCity.Length == 0 || _weatherLoading
            || (_weather is not null && _weatherFor == wanted && DateTimeOffset.Now - _weather.Updated < TimeSpan.FromMinutes(30)))
        {
            return;
        }
        if (_weatherFor != wanted)
        {
            (_weather, _weatherError) = (null, null);
            ShowWeather();
        }
        _weatherFor = wanted;
        _weatherLoading = true;
        try
        {
            _weather = await (_weatherService ??= new WeatherService()).GetAsync(wanted.WeatherCity, unit);
            _weatherError = null;
        }
        catch (Exception e)
        {
            // An old reading would look like the weather now.
            _weather = null;
            _weatherError = e is InvalidOperationException ? e.Message : "Couldn't reach the weather service. It tries again when you open the island.";
            Console.Error.WriteLine($"IslandX: no weather ({e.Message}).");
        }
        _weatherLoading = false;
        ShowWeather();
        if (_s.WeatherCity != wanted.WeatherCity || (_s.TemperatureUnit != TemperatureUnit.Auto && _s.TemperatureUnit != unit))
        {
            RefreshWeather(); // Changed while it was loading.
        }
    }

    // Morning briefing

    readonly TodayLog _today = SafeFile.Read<TodayLog>(TodayPath) ?? new();
    bool _briefingLoading;

    /// <summary>At the start, and when the screen is unlocked.</summary>
    void StartMorning()
    {
        _ = _machine.Desktop.WatchLockAsync(locked =>
        {
            if (!locked)
            {
                DispatcherTimer.RunOnce(ShowBriefingIfDue, TimeSpan.FromSeconds(1.5)); // Once the lock screen has gone.
            }
        });
        DispatcherTimer.RunOnce(ShowBriefingIfDue, TimeSpan.FromSeconds(3));
    }

    bool CanBrief => !_hidden && _face is Face.Compact or Face.Message && !_isReminder;

    /// <summary>The day ahead in one line, the first time the PC is used in the morning (opt-in): meetings and the weather.</summary>
    async void ShowBriefingIfDue()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (!_s.MorningBriefing || _briefingLoading || !CanBrief || !MorningBriefing.IsDue(DateTime.Now, _today.For(today).BriefingShown))
        {
            return;
        }
        _briefingLoading = true;
        try
        {
            if (await _machine.Desktop.IsLockedAsync())
            {
                return;
            }
            int? meetings = null;
            DateTimeOffset? first = null;
            if (_s.CalendarEnabled)
            {
                try
                {
                    var now = DateTimeOffset.Now;
                    var events = await Calendar.GetAsync(new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue)), new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue)));
                    var ahead = events.Where(e => !e.AllDay && e.Start.LocalDateTime.Date == now.LocalDateTime.Date && e.End > now).OrderBy(e => e.Start).ToList();
                    (meetings, first) = (ahead.Count, ahead.FirstOrDefault()?.Start);
                }
                catch (InvalidOperationException)
                {
                    // The calendar can't be read now: meetings are left out.
                }
            }
            if (_s.WeatherEnabled && _s.WeatherCity.Length > 0)
            {
                await Task.WhenAny(RefreshWeatherAsync(), Task.Delay(TimeSpan.FromSeconds(6))); // A slow network: without it.
            }
            // Only a fresh reading: last night's would mislead.
            var weather = _s.WeatherEnabled && _weather is { } w && DateTimeOffset.Now - w.Updated < TimeSpan.FromHours(1) ? w : null;
            string? text = MorningBriefing.Compose(meetings, first, weather?.Temperature, weather?.Description);
            if (text is null || _today.For(today).BriefingShown || !CanBrief)
            {
                return; // Nothing to say, or the island is busy: the next unlock this morning tries again.
            }
            _today.BriefingShown = true;
            SafeFile.Write(TodayPath, _today);
            Say(Icons.Sun, $"Today · {text}", seconds: 10, click: meetings > 0 ? () => OpenPage(DashPage.Calendar) : null);
        }
        finally
        {
            _briefingLoading = false;
        }
    }

    void StopDaily()
    {
        _watch.Stop();
        _weatherService?.Dispose();
    }
}
