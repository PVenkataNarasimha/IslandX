using System.IO;
using System.Windows.Threading;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// The call timer: while an app records from a microphone (a Teams, Zoom or Meet call), the closed
/// island shows the app and how long the call has run, with the microphone's mute state. A click on
/// the island mutes or unmutes the microphone, like the mute shortcut. "Call ended · 42:10" follows.
/// Driven by the camera and microphone watcher; the one-second tick runs only during a call.
/// </summary>
public partial class IslandWindow
{
    readonly CallClock _calls = new();
    readonly DispatcherTimer _callTick = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _callTickWired;

    /// <summary>From the watcher: microphone starts and stops feed the call clock.</summary>
    void TrackCalls(IReadOnlyList<SensorUse> started, IReadOnlyList<SensorUse> stopped)
    {
        if (!_s.CallTimer)
        {
            return;
        }
        var now = DateTimeOffset.Now;
        foreach (var use in stopped.Where(u => u.Sensor == Sensor.Microphone))
        {
            _calls.Stopped(use.App, now);
        }
        foreach (var use in started.Where(u => u.Sensor == Sensor.Microphone))
        {
            _calls.Started(use.App, now);
        }
        if (!_callTickWired)
        {
            _callTickWired = true;
            _callTick.Tick += (_, _) => UpdateCall(first: false);
        }
        if (_calls.Any && !_callTick.IsEnabled)
        {
            UpdateCall(first: true);
            _callTick.Start();
        }
    }

    void UpdateCall(bool first)
    {
        var call = _calls.Current(DateTimeOffset.Now, out var ended);
        if (ended is { } e && call is null)
        {
            PushActivity(new IslandActivity
            {
                Kind = "call",
                Title = "Call ended",
                Value = CallName(e.App) + " · " + CallClock.Format(e.Length),
                Glyph = "\uE720",
                Duration = TimeSpan.FromSeconds(3),
                DismissOnOpen = true,
            });
        }
        if (call is not { } c)
        {
            _callTick.Stop();
            return;
        }
        bool muted = MicMuted();
        PushActivity(new IslandActivity
        {
            Kind = "call",
            Priority = first ? 2 : 1, // The start interrupts; the updates after that give way to other alerts.
            Title = CallName(c.App),
            Value = (muted ? "Muted · " : "") + CallClock.Format(c.Elapsed),
            Glyph = muted ? "\uF781" : "\uE720",
            Tone = muted ? ActivityTone.Bad : ActivityTone.Caution, // Orange like the microphone dot on phones; red while muted.
            Duration = _callTick.Interval + TimeSpan.FromSeconds(2), // Lasts until the next update.
        });
    }

    /// <summary>The call timer was switched off: no timer left on the island.</summary>
    void StopCalls()
    {
        _calls.Clear();
        _callTick.Stop();
    }

    string CallName(string app) => AppName(Path.GetFileName(app).ToLowerInvariant(), app); // As screen time names it: "Zoom".

    bool MicMuted()
    {
        using var own = _mic is null ? new Services.AudioVolume(microphone: true) : null;
        return (_mic ?? own!).Muted;
    }

    /// <summary>A click on the island while it shows a call mutes or unmutes the microphone.</summary>
    bool MuteCallOnClick()
    {
        if (KindOnIsland != "call" || !_calls.Any)
        {
            return false;
        }
        if (_isExpanded)
        {
            Collapse(restoreFocus: false); // The hover preview: back to the timer, which shows the new state.
        }
        ToggleMicMute();
        UpdateCall(first: false);
        return true;
    }
}
