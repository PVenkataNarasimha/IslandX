namespace IslandX.Core;

public enum FocusMode { Pomodoro, Timer, Stopwatch }

/// <summary>
/// Pomodoro (focus, then a break), a countdown timer, or a stopwatch.
/// Pure logic: the caller passes the time, so it is testable and needs no
/// ticking while nobody looks (the window arms one timer for the end).
/// </summary>
public sealed class FocusTimer
{
    TimeSpan _accumulated;
    DateTimeOffset? _startedAt;

    public FocusMode Mode { get; private set; } = FocusMode.Pomodoro;

    /// <summary>Pomodoro only: true during the break.</summary>
    public bool OnBreak { get; private set; }

    /// <summary>Length of the current countdown (unused by the stopwatch).</summary>
    public TimeSpan Length { get; private set; } = TimeSpan.FromMinutes(25);

    /// <summary>Pomodoro only: which focus round this is, 1 to <see cref="Rounds"/>.</summary>
    public int Round { get; private set; } = 1;

    /// <summary>Pomodoro rounds in a set ("Focus 1 of 4").</summary>
    public int Rounds { get; set; } = 4;

    /// <summary>Pomodoro: start the next phase by itself when one ends (otherwise it waits, ready).</summary>
    public bool AutoStartNext { get; set; } = true;

    public bool IsRunning => _startedAt is not null;

    /// <summary>Started at least once since the last reset.</summary>
    public bool HasStarted => IsRunning || _accumulated > TimeSpan.Zero;

    public TimeSpan Elapsed(DateTimeOffset now) =>
        _accumulated + (_startedAt is { } s ? (now - s < TimeSpan.Zero ? TimeSpan.Zero : now - s) : TimeSpan.Zero);

    /// <summary>What the clock face shows: time left for a countdown, time elapsed for the stopwatch.</summary>
    public TimeSpan Shown(DateTimeOffset now)
    {
        if (Mode == FocusMode.Stopwatch)
        {
            return Elapsed(now);
        }
        var left = Length - Elapsed(now);
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    /// <summary>Time until a running countdown ends; null for the stopwatch or while paused.</summary>
    public TimeSpan? Remaining(DateTimeOffset now) =>
        IsRunning && Mode != FocusMode.Stopwatch ? Shown(now) : null;

    public bool IsDone(DateTimeOffset now) => Mode != FocusMode.Stopwatch && Elapsed(now) >= Length;

    /// <summary>Switches mode and resets. <paramref name="length"/> is the focus or timer length.</summary>
    public void SetMode(FocusMode mode, TimeSpan length)
    {
        Mode = mode;
        OnBreak = false;
        Round = 1;
        Length = length > TimeSpan.Zero ? length : TimeSpan.FromMinutes(1);
        Reset();
    }

    public void Start(DateTimeOffset now) => _startedAt ??= now;

    public void Pause(DateTimeOffset now)
    {
        if (_startedAt is not null)
        {
            _accumulated = Elapsed(now);
            _startedAt = null;
        }
    }

    public void Reset()
    {
        _accumulated = TimeSpan.Zero;
        _startedAt = null;
    }

    /// <summary>A countdown ended. Pomodoro moves to the break (or back to focus) and keeps running; a timer stops.</summary>
    public void Finish(DateTimeOffset now, TimeSpan focus, TimeSpan pause)
    {
        if (Mode == FocusMode.Pomodoro)
        {
            if (OnBreak)
            {
                Round = Round >= Math.Max(1, Rounds) ? 1 : Round + 1; // After the last break a new set starts.
            }
            OnBreak = !OnBreak;
            Length = OnBreak ? pause : focus;
            Reset();
            if (AutoStartNext)
            {
                Start(now);
            }
        }
        else
        {
            Reset();
        }
    }

    /// <summary>A countdown gets more time (+1 min, +5 min); the stopwatch is unchanged.</summary>
    public void AddTime(TimeSpan extra)
    {
        if (Mode != FocusMode.Stopwatch && extra > TimeSpan.Zero)
        {
            Length = TimeSpan.FromMinutes(Math.Min((Length + extra).TotalMinutes, 24 * 60));
        }
    }

    /// <summary>"18:38", or "1:02:09" past an hour.</summary>
    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
}
