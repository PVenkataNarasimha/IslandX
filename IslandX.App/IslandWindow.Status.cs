using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Activities (short messages in the widened closed island), the battery
/// and the system monitor page. All event driven: the battery listens to
/// WM_POWERBROADCAST; the system monitor samples only while its page is open.
/// </summary>
public partial class IslandWindow
{
    readonly ActivityQueue _activities = new();
    readonly DispatcherTimer _activityTimer = new();
    readonly DispatcherTimer _statsTimer = new();
    readonly Spring _act = new(), _charge = new();

    BatteryState _battery = BatteryState.None;
    int _lowWarnLevel;
    IntPtr _batteryNotify;
    SystemMonitor? _stats;

    bool ShowingActivity => _activities.Current is not null && !_isExpanded;

    /// <summary>The kind of activity on the island when it opened (opening pauses it).</summary>
    string? _openedOnKind;

    /// <summary>
    /// What a click on the island refers to: the activity it shows, or while a hover preview is open, the one
    /// it showed when the pointer arrived. A click almost always follows the hover preview, which pauses it.
    /// </summary>
    string? KindOnIsland => _isExpanded ? _openedOnKind : _activities.Current?.Kind;

    void InitStatus()
    {
        _charge.Snap(1);
        _activityTimer.Tick += (_, _) => NextActivity();
        _statsTimer.Tick += (_, _) =>
        {
            _statsTimer.Interval = TimeSpan.FromSeconds(1); // The first tick comes sooner.
            SampleStats();
        };
        View.PageChanged += byClick =>
        {
            if (byClick && _isExpanded && !_pinned)
            {
                Expand(pinned: true); // Like the media buttons: using the island keeps it open.
            }
            RefreshStats();
        };
    }

    /// <summary>Called once the window has a handle.</summary>
    void StartBattery()
    {
        _battery = PowerStatus.Read();
        _lowWarnLevel = LowLevel(_battery);
        _batteryNotify = PowerStatus.RegisterPercentageNotification(_hwnd);
        RefreshBattery();
    }

    int LowLevel(BatteryState b) => b.LowLevel(_s.BatteryLowPercent, _s.BatteryCriticalPercent);

    /// <summary>WM_POWERBROADCAST: the charger, battery saver or the percentage changed.</summary>
    void OnPowerChanged()
    {
        var prev = _battery;
        _battery = PowerStatus.Read();
        RefreshBatteryTile();
        var b = _battery;
        int level = LowLevel(b);
        if (_s.BatteryActivities && b.HasBattery)
        {
            string value = b.Percent >= 0 ? $"{b.Percent}%" : "";
            if (prev.AcOnline != b.AcOnline && prev.HasBattery)
            {
                PushActivity(new IslandActivity
                {
                    Kind = "power",
                    Priority = 2,
                    Title = b.AcOnline ? "Charging" : "On battery",
                    Value = value,
                    Percent = b.Percent,
                    Charging = b.AcOnline,
                    ChargingEffect = b.AcOnline && _s.ChargingAnimation,
                    Tone = b.AcOnline ? ActivityTone.Good : level > 0 ? ActivityTone.Bad : ActivityTone.Normal,
                });
            }
            if (_s.ChargedActivity && b.ReachedCharge(prev, _s.ChargedPercent))
            {
                PushActivity(new IslandActivity
                {
                    Kind = "charged",
                    Priority = 2,
                    Title = b.Percent >= 100 ? "Fully charged" : "Charged",
                    Value = value,
                    Percent = b.Percent,
                    Charging = true,
                    Tone = ActivityTone.Good,
                    Duration = TimeSpan.FromSeconds(5),
                });
            }
            if (level > _lowWarnLevel)
            {
                PushActivity(new IslandActivity
                {
                    Kind = "battery",
                    Priority = level == 2 ? 4 : 3,
                    Title = level == 2 ? "Battery critically low" : "Low battery",
                    Value = value,
                    Percent = b.Percent,
                    Tone = ActivityTone.Bad,
                    Duration = TimeSpan.FromSeconds(5),
                });
            }
        }
        _lowWarnLevel = level;
        RefreshBattery();
    }

    void RefreshBattery()
    {
        View.SetBattery(_battery, _s.BatteryInPanel, _s.BatteryCompact, LowLevel(_battery));
        View.Dashboard.SetBattery(_battery, View.BatteryFill(_battery, LowLevel(_battery)));
    }

    /// <summary>True while the island is open (hover panel or dashboard): not a moment to restart for an update.</summary>
    public bool IsOpen => _isExpanded;

    /// <summary>A short message on the closed island from outside the island (the updater).</summary>
    public void ShowNotice(string kind, string title, string value, string glyph) => PushActivity(new IslandActivity
    {
        Kind = kind,
        Priority = 2,
        Title = title,
        Value = value,
        Glyph = glyph,
        Duration = TimeSpan.FromSeconds(6),
    });

    // Activities: a port of the C++ queue. Hidden islands drop them; an open island keeps them for later.

    void PushActivity(IslandActivity activity)
    {
        if (!IsVisible)
        {
            return;
        }
        bool wasShowing = ShowingActivity;
        string? kind = _activities.Current?.Kind;
        if (_activities.Push(activity, Environment.TickCount64, _isExpanded))
        {
            // The same kind updates in place (volume key held down): no fade between them.
            StartActivity(crossFade: wasShowing && kind != activity.Kind, sameKind: wasShowing && kind == activity.Kind);
        }
    }

    void StartActivity(bool crossFade, bool sameKind = false)
    {
        var a = _activities.Current!;
        if (sameKind && (a.Kind is "volume" or "brightness" or "calendar" or "water" or "micmute" || a is { Kind: PhoneSendingKind, Level: > 0 }))
        {
            View.SetActivity(a); // Just the new level or countdown; keep the island as it is.
            _activityTimer.Stop();
            _activityTimer.Interval = a.Duration;
            _activityTimer.Start();
            return;
        }
        View.SetActivity(a);
        _activityTimer.Stop();
        _activityTimer.Interval = a.Duration;
        _activityTimer.Start();
        if (a.ChargingEffect && _s.Motion != MotionPreference.Off && !ReducedMotion)
        {
            _charge.Snap(0);
            _charge.Target = 1; // The icon fills up.
        }
        else
        {
            _charge.Snap(1);
        }
        if (crossFade)
        {
            _act.Value = Math.Min(_act.Value, 0.35); // Fade the new text in over the old.
            _act.Velocity = 0;
        }
        View.FlashEdge();
        UpdateTargets();
        ResetIdle(); // An activity brings a faded island back.
        Animate();
    }

    /// <summary>The current activity is done (or the island closed): show the next one, or shrink.</summary>
    void NextActivity()
    {
        _activityTimer.Stop();
        if (_isExpanded)
        {
            return;
        }
        bool wasShowing = _activities.Current is not null;
        if (_activities.Next(Environment.TickCount64) is not null)
        {
            StartActivity(crossFade: wasShowing);
        }
        else
        {
            View.StopCenterAnimation(); // Nothing keeps animating once the message has gone.
            UpdateTargets();
            ResetIdle(); // Hidden presence: gone again.
            Animate();
        }
    }

    /// <summary>The island opens: the running activity waits until it closes.</summary>
    void PauseActivity()
    {
        _openedOnKind = _activities.Current?.Kind;
        _activityTimer.Stop();
        View.StopCenterAnimation();
        _activities.Pause(Environment.TickCount64);
    }

    void ClearActivities()
    {
        _activityTimer.Stop();
        _activities.Clear();
    }

    // System monitor: measured only while its page is open and visible.

    void RefreshStats()
    {
        RefreshControls(); // Same moments: page, expansion or visibility changed.
        View.SetSystemPage(_s.SystemMonitorEnabled);
        // The small System page, or the dashboard's Home (rings) and System pages.
        bool on = _isExpanded && IsVisible && (_dashboard
            ? View.Dashboard.Page is DashPage.Home or DashPage.System
            : _s.SystemMonitorEnabled && View.Page == IslandPage.System);
        if (on && _stats is null)
        {
            _stats = new SystemMonitor();
            _stats.Error += m => LogMessage?.Invoke(m);
            SampleStats(); // Primes the differences; values follow on the first tick.
            _statsTimer.Interval = TimeSpan.FromMilliseconds(400);
            _statsTimer.Start();
        }
        else if (!on && _stats is not null)
        {
            _statsTimer.Stop();
            _stats.Dispose();
            _stats = null;
        }
    }

    void SampleStats()
    {
        if (_stats is not null)
        {
            var sample = _stats.Sample();
            View.SetStats(sample);
            View.Dashboard.SetStats(sample);
        }
    }

    void StopStatus()
    {
        _activityTimer.Stop();
        _statsTimer.Stop();
        _stats?.Dispose();
        _stats = null;
        PowerStatus.Unregister(_batteryNotify);
        _batteryNotify = IntPtr.Zero;
    }
}
