using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Pages;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// Screen time (the app in front, counted between changes, as on Windows and in the same files), the focus
/// guard (a nudge when a distracting app or website comes to the front during a focus round), the distracting
/// apps' daily limit, the screen time limit, and the daily and weekly summaries.
/// On Ubuntu the app in front comes from IslandX's GNOME extension; without it, none of this counts.
/// </summary>
partial class IslandWindow
{
    static readonly string ScreenTimePath = Path.Combine(SettingsStore.DefaultDirectory, "screentime.json");
    static readonly string WeekPath = Path.Combine(SettingsStore.DefaultDirectory, "screentime-week.json");

    FrontApp? _front;
    readonly FocusGuard _guard = new();
    ScreenTimeDay _screen = SafeFile.Read<ScreenTimeDay>(ScreenTimePath) is { } day && day.Date == DateOnly.FromDateTime(DateTime.Now) ? day : new();
    readonly ScreenTimeWeek _week = SafeFile.Read<ScreenTimeWeek>(WeekPath) ?? new();
    FrontApp.State _frontState = FrontApp.State.Off;
    (string Key, string Name, string Id)? _screenApp;

    /// <summary>The app in front, counted or not (the focus nudge works without screen time, as on Windows).</summary>
    string _frontKey = "";
    DateTime _screenSince, _screenSaved;
    string? _siteNow;
    DateTime _siteSince;
    DateOnly? _limitAlerted;
    DateTime? _appLimitReminded;
    bool _locked, _summaryLoading;

    void StartScreenTime()
    {
        _screen.Apps ??= [];
        var front = _front = new FrontApp(_machine) { Titles = SitesWatched };
        front.Changed += OnFront;
        _ = _machine.Desktop.WatchLockAsync(locked =>
        {
            FlushScreenTime();
            _locked = locked;
            OnFront(locked ? default : front.Current); // Locked: nothing is in front; unlocked: a new span.
        });
        ReadFrontState();
    }

    /// <summary>After a settings change: screen time may have been turned on or off, and the lists changed.</summary>
    void ApplyScreenTime()
    {
        if (_front is { } front)
        {
            OnFront(front.Current);
            if (front.Titles != SitesWatched)
            {
                front.Titles = SitesWatched; // Window titles only while websites are listed.
                _ = front.StartAsync();
            }
        }
        ShowScreenTime();
    }

    /// <summary>Asks the extension; at the start, after Settings turned it on, and when the page is opened.</summary>
    async void ReadFrontState()
    {
        if (_front is { } front)
        {
            _frontState = await front.ReadStateAsync();
            ShowScreenTime();
        }
    }

    void StopScreenTime()
    {
        FlushScreenTime();
        SaveScreenTime();
    }

    /// <summary>A Pomodoro focus round runs (not a break, not paused).</summary>
    bool Focusing => _focus is { Mode: FocusMode.Pomodoro, OnBreak: false, IsRunning: true };

    bool AppLimitOn => _s.ScreenTimeEnabled && _s.DistractingLimitMinutes > 0 && (_s.DistractingApps.Count > 0 || _s.DistractingSites.Count > 0);

    bool SitesWatched => _s.ScreenTimeEnabled && _s.DistractingSites.Count > 0;

    /// <summary>Another app came to the front, or the title changed (another tab).</summary>
    void OnFront(Front front)
    {
        if (front.Name == "IslandX" || LinuxApps.Key(front.Id) == "islandx")
        {
            return; // IslandX's own windows: the app behind is still "in front".
        }
        FlushScreenTime();
        string key = LinuxApps.Key(front.Id is { Length: > 0 } id ? id : front.Name);
        HideForApp(_s.ExcludedApps.Count > 0 && LinuxApps.Matches(key, _s.ExcludedApps));
        string before = _frontKey;
        _frontKey = _locked ? "" : key;
        _screenApp = !_s.ScreenTimeEnabled || _frontKey.Length == 0 ? null : (key, front.Name.Length > 0 ? front.Name : key, front.Id);
        _screenSince = DateTime.Now;
        bool siteArrived = TrackSite(front, key);
        if (siteArrived || _frontKey != before)
        {
            CheckDistraction();
        }
        CheckAppLimit();
    }

    bool TrackSite(Front front, string key)
    {
        string? site = SitesWatched && !_locked && LinuxApps.IsBrowser(key) ? SiteMatch.InTitle(front.Title, _s.DistractingSites) : null;
        bool arrived = site is not null && site != _siteNow;
        (_siteNow, _siteSince) = (site, DateTime.Now);
        return arrived;
    }

    bool DistractingInFront => _siteNow is not null || LinuxApps.Matches(_frontKey, _s.DistractingApps);

    /// <summary>During a focus round, a distracting app or site that comes to the front gets a nudge (not more than every two minutes).</summary>
    void CheckDistraction()
    {
        if ((_s.DistractingApps.Count == 0 && _s.DistractingSites.Count == 0) || !Focusing)
        {
            return;
        }
        var now = DateTimeOffset.Now;
        if (_guard.OnDistraction(DistractingInFront, focusing: true, now))
        {
            Say(Icons.Timer, $"Back to focus? · {FocusTimer.Format(_focus.Shown(now))} left", seconds: 4);
        }
    }

    /// <summary>After an app came to the front, and every 15 s: reminds while a distracting app is in front past the day's budget.</summary>
    void CheckAppLimit()
    {
        if (!AppLimitOn || _locked || _hidden || _screenApp is null)
        {
            return;
        }
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        double used = AppLimit.Used(_screen, today, LinuxApps.InList(_screen.Apps.Keys, _s.DistractingApps), _s.DistractingSites);
        if (!AppLimit.ShouldRemind(_s.DistractingLimitMinutes, DistractingInFront, used, now, _appLimitReminded))
        {
            return;
        }
        _appLimitReminded = now;
        Say(Icons.Hourglass, $"Daily limit reached · {ScreenTimeDay.Format(used)} of {ScreenTimeDay.Format(_s.DistractingLimitMinutes * 60.0)}", seconds: 5);
    }

    void FlushScreenTime()
    {
        var now = DateTime.Now;
        if (_screenApp is { } app)
        {
            _screen.Add(app.Key, app.Name, app.Id, _screenSince, now);
            _screenSince = now;
        }
        if (_siteNow is { } site)
        {
            _screen.AddSite(site, _siteSince, now);
            _siteSince = now;
        }
        TrackWeek(save: false);
        if (now - _screenSaved > TimeSpan.FromMinutes(1))
        {
            SaveScreenTime(); // At most once a minute.
        }
    }

    void SaveScreenTime()
    {
        _screenSaved = DateTime.Now;
        if (_screen.Apps.Count > 0 || File.Exists(ScreenTimePath))
        {
            SafeFile.Write(ScreenTimePath, _screen);
            TrackWeek(save: true);
        }
    }

    /// <summary>Keeps today's total in the week, and says once a day when the screen time limit is passed.</summary>
    void TrackWeek(bool save)
    {
        if (_screen.Date == default)
        {
            return;
        }
        _week.Record(_screen.Date, _screen.TotalSeconds);
        if (save)
        {
            SafeFile.Write(WeekPath, _week);
        }
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_s.ScreenTimeEnabled && ScreenTimeLimit.ShouldAlert(_s.ScreenTimeLimitMinutes, _screen.Date == today ? _screen.TotalSeconds : 0, today, _limitAlerted))
        {
            _limitAlerted = today;
            Say(Icons.Hourglass, $"Screen time limit · {ScreenTimeDay.Format(_screen.TotalSeconds)} today", seconds: 5, click: () => OpenPage(DashPage.ScreenTime));
        }
    }

    /// <summary>For Settings: forgets today and the week.</summary>
    void ClearScreenTime()
    {
        _screen = new ScreenTimeDay { Date = DateOnly.FromDateTime(DateTime.Now) };
        _week.Days.Clear();
        _screenSince = DateTime.Now;
        SafeFile.Write(ScreenTimePath, _screen);
        SafeFile.Write(WeekPath, _week);
        ShowScreenTime();
    }

    /// <summary>Every 15 seconds (the daily timer): counts the app in front up to now, and the summaries.</summary>
    void ScreenTick()
    {
        if (_s.ScreenTimeEnabled)
        {
            FlushScreenTime();
            CheckAppLimit();
            if (IsOpen(DashPage.ScreenTime))
            {
                ShowScreenTime();
            }
        }
        if (!_s.DailySummary || !CanBrief || _locked || _summaryLoading)
        {
            return;
        }
        var now = DateTime.Now;
        var log = _today.For(DateOnly.FromDateTime(now));
        if (DailySummary.IsDue(_s.DailySummaryHour, now, log.SummaryShown))
        {
            ShowDailySummary();
        }
        else if (_s.WeeklySummary && log.SummaryShown && _face == Face.Compact && DailySummary.IsWeekDue(_s.DailySummaryHour, now, log.WeekSummaryShown))
        {
            ShowWeekSummary(); // Sundays, once the day's summary has gone.
        }
    }

    /// <summary>Today in one line: screen time against yesterday and the top app, focus, water and meetings. A click shows the breakdown.</summary>
    async void ShowDailySummary()
    {
        _summaryLoading = true;
        var today = DateOnly.FromDateTime(DateTime.Now);
        int? meetings = null;
        if (_s.CalendarEnabled)
        {
            try
            {
                var now = DateTimeOffset.Now;
                var events = await Calendar.GetAsync(new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue)), new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue)));
                meetings = events.Count(e => !e.AllDay && e.Start.LocalDateTime.Date == now.LocalDateTime.Date && e.End <= now);
            }
            catch (InvalidOperationException)
            {
                // The calendar can't be read now: meetings are left out.
            }
        }
        _summaryLoading = false;
        var log = _today.For(today);
        if (log.SummaryShown || !CanBrief || _locked)
        {
            return; // The next tick tries again.
        }
        FlushScreenTime();
        bool screen = _s.ScreenTimeEnabled && _frontState == FrontApp.State.Working && _screen.Date == today;
        log.SummaryShown = true;
        SafeFile.Write(TodayPath, _today);
        double[] week = _week.Last7(today);
        string text = DailySummary.Compose(screen ? _screen.TotalSeconds : 0, screen ? _screen.Top(1).FirstOrDefault()?.Name : null,
            log.FocusRounds, log.FocusMinutes, _water.Today(today), _s.WaterGoal, meetings, screen ? week[^2] : 0);
        Say(Icons.Chart, $"Your day · {text}", seconds: 12, click: () => OpenPage(DashPage.ScreenTime));
    }

    void ShowWeekSummary()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        FlushScreenTime();
        var log = _today.For(today);
        log.WeekSummaryShown = true;
        SafeFile.Write(TodayPath, _today);
        string text = DailySummary.ComposeWeek(_s.ScreenTimeEnabled ? _week.Last7(today) : new double[7], log.FocusWeek, today);
        Say(Icons.Chart, $"Your week · {text}", seconds: 12, click: () => OpenPage(DashPage.ScreenTime));
    }

    /// <summary>A Pomodoro round ended: counted for the summary; with distracting apps listed, how the round went.</summary>
    string? EndFocusRound()
    {
        _today.AddFocusRound(DateOnly.FromDateTime(DateTime.Now), _focus.Length);
        SafeFile.Write(TodayPath, _today);
        string? how = _s.DistractingApps.Count > 0 || _s.DistractingSites.Count > 0 ? FocusGuard.Summary(_guard.Distractions) : null;
        _guard.Reset();
        return how;
    }

    void ShowScreenTime()
    {
        var page = _dash.ScreenTimeView;
        if (!_s.ScreenTimeEnabled)
        {
            page.ShowOff($"Screen time counts how long each app is in front, on this {Os.Computer} only.", "Turn it on", () => ChangeSettings(s => s.ScreenTimeEnabled = true));
            return;
        }
        switch (_frontState)
        {
            case FrontApp.State.Working:
                var today = DateOnly.FromDateTime(DateTime.Now);
                page.ShowOff(null, null, null);
                page.Show(_screen, _week.Last7(today), today, _s.ScreenTimeLimitMinutes);
                break;
            case FrontApp.State.NeedsLogin:
                page.ShowOff("IslandX's GNOME extension is on, and starts at your next login. Log out and in again once; screen time counts from then.", "Check again", ReadFrontState);
                break;
            case FrontApp.State.NotGnome:
                page.ShowOff("Screen time needs the GNOME desktop: only GNOME's shell can tell which app is in front.", null, null);
                break;
            case FrontApp.State.OldGnome:
                page.ShowOff("Screen time needs GNOME 45 or later (Ubuntu 23.10 or later): IslandX's extension can't run on this GNOME.", null, null);
                break;
            default:
                page.ShowOff("On Ubuntu only the desktop knows which app is in front. IslandX's small GNOME extension tells IslandX that, and nothing else, on this PC.",
                    "Turn on the extension", EnableFrontApp);
                break;
        }
    }

    async void EnableFrontApp()
    {
        if (_front is null)
        {
            return;
        }
        if (await _front.EnableAsync() is { } error)
        {
            Say(Icons.Warning, error, seconds: 6);
        }
        DispatcherTimer.RunOnce(ReadFrontState, TimeSpan.FromSeconds(1));
    }
}
