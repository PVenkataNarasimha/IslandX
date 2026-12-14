namespace IslandX.Core;

/// <summary>
/// Times calls for the island's call timer: a call runs from when an app starts recording from a
/// microphone until it stops. Apps often let go of the microphone for a moment (switching devices,
/// a muted Teams call reopening it), so a stop counts only after <see cref="Grace"/>; starting again
/// within it continues the same call. With several apps recording, the one that started first is shown.
/// Times come from the caller, so it is testable.
/// </summary>
public sealed class CallClock
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(8);

    readonly Dictionary<string, DateTimeOffset> _since = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, DateTimeOffset> _stoppedAt = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An app started recording.</summary>
    public void Started(string app, DateTimeOffset now)
    {
        if (!_stoppedAt.Remove(app))
        {
            _since.TryAdd(app, now);
        }
    }

    /// <summary>An app stopped recording: its call ends once <see cref="Grace"/> has passed.</summary>
    public void Stopped(string app, DateTimeOffset now)
    {
        if (_since.ContainsKey(app))
        {
            _stoppedAt.TryAdd(app, now);
        }
    }

    /// <summary>
    /// The microphone watcher was made again (a headset plugged in) and reads what records now as its
    /// starting point, without reporting it: calls by apps no longer recording stop.
    /// </summary>
    public void StopAllExcept(IEnumerable<string> recording, DateTimeOffset now)
    {
        var keep = recording.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string app in _since.Keys.Where(a => !keep.Contains(a)).ToList())
        {
            Stopped(app, now);
        }
    }

    /// <summary>
    /// The call to show: its app and how long it has run, or null when there is none.
    /// Calls whose grace has passed are dropped; <paramref name="ended"/> gets the last one that ended, if any.
    /// </summary>
    public (string App, TimeSpan Elapsed)? Current(DateTimeOffset now, out (string App, TimeSpan Length)? ended)
    {
        ended = null;
        foreach (var (app, stopped) in _stoppedAt.Where(s => now - s.Value >= Grace).ToList())
        {
            ended = (app, stopped - _since[app]);
            _stoppedAt.Remove(app);
            _since.Remove(app);
        }
        if (_since.Count == 0)
        {
            return null;
        }
        var first = _since.MinBy(s => s.Value);
        return (first.Key, now - first.Value);
    }

    public bool Any => _since.Count > 0;

    public void Clear()
    {
        _since.Clear();
        _stoppedAt.Clear();
    }

    /// <summary>"4:05", or "1:02:09" from an hour on.</summary>
    public static string Format(TimeSpan t)
    {
        t = t < TimeSpan.Zero ? TimeSpan.Zero : t;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}
