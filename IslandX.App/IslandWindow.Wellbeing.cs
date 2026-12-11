using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Break reminders (rest the eyes, stretch) after unbroken use, the end-of-day summary, and the
/// distracting apps' daily limit while one stays in front. One timer every 15 seconds, only while any is on.
/// </summary>
public partial class IslandWindow
{
    readonly DispatcherTimer _wellbeingTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    readonly BreakTracker _breaks = new();
    TodayLog _today = new();
    bool _wellbeingWired, _summaryLoading;

    static string TodayPath => Path.Combine(SettingsStore.DefaultDirectory, "today.json");

    /// <summary>From <see cref="Apply"/>: starts or stops the timer after a settings change.</summary>
    void ApplyWellbeing()
    {
        if (!_wellbeingWired)
        {
            _wellbeingWired = true;
            _today = Load<TodayLog>(TodayPath) ?? new TodayLog();
            _wellbeingTimer.Tick += (_, _) => WellbeingTick();
        }
        if (!_s.BreakReminders)
        {
            _breaks.Reset();
        }
        if (_s.BreakReminders || _s.DailySummary || AppLimitOn || SitesWatched)
        {
            _wellbeingTimer.Start();
        }
        else
        {
            _wellbeingTimer.Stop();
        }
    }

    void WellbeingTick()
    {
        var now = DateTimeOffset.Now;
        if (_s.BreakReminders)
        {
            // Locked, or a Pomodoro break under way: that is already a break.
            bool away = _locked || (_focus.Mode == FocusMode.Pomodoro && _focus.OnBreak && _focus.IsRunning);
            if (_breaks.Update(now, NativeMethods.IdleTime(), away,
                    TimeSpan.FromMinutes(_s.EyeBreakMinutes), TimeSpan.FromMinutes(_s.StretchBreakMinutes)) is { } due)
            {
                ShowBreak(due);
            }
        }
        if (SitesWatched)
        {
            // A tab switch doesn't change the window in front, so it is seen here: the same nudge as an app.
            // (A site that comes to the front with its window gets it from OnForegroundChanged.)
            var fg = ForegroundWatcher.Foreground();
            if (TrackSite(fg))
            {
                CheckDistraction(fg);
            }
        }
        if (AppLimitOn)
        {
            FlushScreenTime(); // Count the app in front up to now.
            CheckAppLimit();
        }
        // Not while the island is hidden (a full-screen app, or hidden by hand) or open (an activity queued
        // behind the open island is dropped after ActivityQueue.MaxWaitMs): it waits, rather than counting as shown.
        if (_s.DailySummary && IsVisible && !_locked && !_isExpanded && !_summaryLoading)
        {
            var log = _today.For(DateOnly.FromDateTime(now.LocalDateTime));
            if (DailySummary.IsDue(_s.DailySummaryHour, now.LocalDateTime, log.SummaryShown))
            {
                ShowDailySummary();
            }
            else if (_s.WeeklySummary && log.SummaryShown && !ShowingActivity
                && DailySummary.IsWeekDue(_s.DailySummaryHour, now.LocalDateTime, log.WeekSummaryShown))
            {
                ShowWeekSummary(); // Sundays: once the day's summary has gone and the island is free.
            }
        }
    }

    void ShowBreak(BreakKind kind)
    {
        DiagnosticsLog.Set("break-reminder", new DiagResult(DiagState.Working, $"Showed a {(kind == BreakKind.Eye ? "eye break" : "stretch")} reminder at {DateTime.Now:t}."));
        PushActivity(kind == BreakKind.Eye
            ? new IslandActivity
            {
                Kind = "break",
                Priority = 2,
                Title = "Rest your eyes",
                Value = "Look 20 ft away for 20 s",
                Glyph = "",
                Duration = TimeSpan.FromSeconds(20),
                DismissOnOpen = true,
            }
            : new IslandActivity
            {
                Kind = "break",
                Priority = 2,
                Title = "Time to stretch",
                Value = (_s.StretchBreakMinutes % 60 == 0 ? $"{_s.StretchBreakMinutes / 60}h" : ScreenTimeDay.Format(_s.StretchBreakMinutes * 60.0)) + " at the screen",
                Glyph = "",
                Duration = TimeSpan.FromSeconds(10),
                DismissOnOpen = true,
            });
    }

    /// <summary>A Pomodoro focus round finished: counted for today's summary.</summary>
    void LogFocusRound(TimeSpan length)
    {
        _today.AddFocusRound(DateOnly.FromDateTime(DateTime.Now), length);
        Save(TodayPath, _today);
    }

    /// <summary>Today in one line on the island: screen time and top app, focus, water and meetings.</summary>
    async void ShowDailySummary()
    {
        _summaryLoading = true;
        var today = DateOnly.FromDateTime(DateTime.Now);
        int? meetings = null;
        if (AppPackage.IsPackaged && _s.CalendarEnabled)
        {
            try
            {
                var now = DateTimeOffset.Now;
                var events = await CalendarReader.GetAsync(new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue)), TimeSpan.FromDays(1));
                meetings = events.Count(e => !e.AllDay && e.Start.LocalDateTime.Date == now.LocalDateTime.Date && e.End <= now);
            }
            catch (Exception e) when (e is InvalidOperationException or COMException or UnauthorizedAccessException)
            {
                meetings = null; // The calendar can't be read now: leave meetings out.
            }
        }
        _summaryLoading = false;
        if (_today.For(today).SummaryShown || !IsVisible || _locked || _isExpanded)
        {
            return; // Shown while the calendar was read, or the island can't show it now: the next tick tries again.
        }
        FlushScreenTime(); // Include the app in front right now.
        bool screen = _s.ScreenTimeEnabled && _screen.Date == today;
        var log = _today.For(today);
        log.SummaryShown = true;
        Save(TodayPath, _today);
        DiagnosticsLog.Set("daily-summary", new DiagResult(DiagState.Working, $"Showed the daily summary at {DateTime.Now:t}."));
        double[] week = _week.Last7(today);
        PushActivity(new IslandActivity
        {
            Kind = "summary",
            Priority = 2,
            Title = "Your day",
            Value = DailySummary.Compose(screen ? _screen.TotalSeconds : 0, screen ? _screen.Top(1).FirstOrDefault()?.Name : null,
                log.FocusRounds, log.FocusMinutes, _water.Today(today), _s.WaterGoal, meetings, screen ? week[^2] : 0),
            Glyph = "",
            Duration = TimeSpan.FromSeconds(12),
            // Not DismissOnOpen: a hover preview pauses it, and it shows again when the island closes.
        });
    }

    /// <summary>Sundays, after the daily summary: the week in one line.</summary>
    void ShowWeekSummary()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        FlushScreenTime(); // Today's screen time up to now, in the week.
        var log = _today.For(today);
        log.WeekSummaryShown = true;
        Save(TodayPath, _today);
        PushActivity(new IslandActivity
        {
            Kind = "weeksummary",
            Priority = 2,
            Title = "Your week",
            Value = DailySummary.ComposeWeek(_s.ScreenTimeEnabled ? _week.Last7(today) : new double[7], log.FocusWeek, today),
            Glyph = "",
            Duration = TimeSpan.FromSeconds(12),
            // Not DismissOnOpen, like the day's summary.
        });
    }

    /// <summary>The daily or weekly summary is on the island: a click opens its breakdown.</summary>
    bool SummaryOnIsland => KindOnIsland is "summary" or "weeksummary";

    void StopWellbeing() => _wellbeingTimer.Stop();

    // Morning briefing

    bool _briefingLoading;

    /// <summary>At start-up and at each unlock: the day ahead, once a morning (opt-in), after the greeting.</summary>
    async void ShowBriefingIfDue()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (!_s.MorningBriefing || _briefingLoading || !IsVisible || _locked || _isExpanded
            || !MorningBriefing.IsDue(DateTime.Now, _today.For(today).BriefingShown))
        {
            return;
        }
        _briefingLoading = true;
        try
        {
            int? meetings = null;
            DateTimeOffset? first = null;
            if (AppPackage.IsPackaged && _s.CalendarEnabled)
            {
                try
                {
                    var now = DateTimeOffset.Now;
                    var events = await CalendarReader.GetAsync(new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue)), TimeSpan.FromDays(1));
                    var ahead = events.Where(e => !e.AllDay && e.Start.LocalDateTime.Date == now.LocalDateTime.Date && e.End > now)
                        .OrderBy(e => e.Start).ToList();
                    meetings = ahead.Count;
                    first = ahead.FirstOrDefault()?.Start;
                }
                catch (Exception e) when (e is InvalidOperationException or COMException or UnauthorizedAccessException)
                {
                    meetings = null; // The calendar can't be read now: leave meetings out.
                }
            }
            if (_s.WeatherEnabled && _s.WeatherCity.Length > 0)
            {
                await Task.WhenAny(RefreshWeatherAsync(), Task.Delay(TimeSpan.FromSeconds(6))); // Slow network: go without.
            }
            // Only a fresh reading: last night's (IslandX kept running while the PC slept) would mislead.
            var weather = _s.WeatherEnabled && _weatherError is null && _weather is { } w
                && DateTimeOffset.Now - w.Updated < TimeSpan.FromHours(1) ? _weather : null;
            string? text = MorningBriefing.Compose(meetings, first, weather?.Temperature, weather?.Description);
            if (text is null || _today.For(today).BriefingShown || !IsVisible || _locked || _isExpanded)
            {
                // Nothing to say (calendar and weather both off or unreachable), already shown, or the island
                // was opened or locked meanwhile: the next unlock this morning tries again.
                return;
            }
            _today.BriefingShown = true;
            Save(TodayPath, _today);
            PushActivity(new IslandActivity
            {
                Kind = "briefing",
                Priority = 1, // Like the greeting: waits for it to finish.
                Title = "Today",
                Value = text,
                Glyph = "\uE787",
                Duration = TimeSpan.FromSeconds(10),
                // Not DismissOnOpen: a hover right after unlocking would take it away unread; it pauses instead.
            });
        }
        finally
        {
            _briefingLoading = false;
        }
    }
}
