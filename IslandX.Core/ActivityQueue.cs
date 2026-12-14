namespace IslandX.Core;

/// <summary>Colors an activity's icon and value: the theme's text color, green, or red.</summary>
/// <summary>The colour of the icon and value: Good is green, Bad red, Caution orange (the microphone, as on phones).</summary>
public enum ActivityTone { Normal, Good, Bad, Caution }

/// <summary>
/// A short message that widens the closed island for a few seconds
/// ("Charging 54%", "Low battery 18%"). Kind groups activities of the same
/// source: a new one replaces the old one instead of queueing behind it.
/// </summary>
public sealed record IslandActivity
{
    public required string Kind { get; init; }

    /// <summary>Higher interrupts lower; equal waits its turn.</summary>
    public int Priority { get; init; } = 1;

    public string Title { get; init; } = "";
    public string Value { get; init; } = "";

    /// <summary>Battery level for the icon, 0-100, or -1 for a full icon.</summary>
    public int Percent { get; init; } = -1;

    public bool Charging { get; init; }

    /// <summary>The battery icon fills up when the activity appears.</summary>
    public bool ChargingEffect { get; init; }

    public ActivityTone Tone { get; init; }

    /// <summary>An icon (Segoe Fluent Icons character) instead of the battery.</summary>
    public string Glyph { get; init; } = "";

    /// <summary>A picture file shown small instead of the icon (a screenshot); empty = none.</summary>
    public string ImagePath { get; init; } = "";
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>A level bar between the title and the value (volume), 0..1; below 0 = no bar.</summary>
    public double Level { get; init; } = -1;

    /// <summary>Only the title, centered, no icon (your message, the greeting with its mark).</summary>
    public bool Centered { get; init; }

    /// <summary>Colours for a centered title (#RRGGBB): one = solid, two = a gradient. Empty = the theme's text colour.</summary>
    public IReadOnlyList<string> TitleColors { get; init; } = [];

    /// <summary>How a centered title enters.</summary>
    public MessageAnimation Animation { get; init; } = MessageAnimation.Fade;

    /// <summary>Opening the island takes it away instead of pausing it for later.</summary>
    public bool DismissOnOpen { get; init; }

    /// <summary>The app's own mark before the title (the greeting).</summary>
    public bool Mark { get; init; }
}

/// <summary>
/// Decides which activity is on screen. A port of the C++ island's queue
/// (ported from the earlier C++ version's PushActivity / NextActivity). Times are milliseconds
/// from any steady clock, so it is testable.
/// </summary>
public sealed class ActivityQueue
{
    /// <summary>A queued activity older than this is stale and dropped.</summary>
    public const long MaxWaitMs = 15_000;

    readonly List<(IslandActivity Activity, long QueuedAt)> _waiting = [];

    /// <summary>The activity on screen (or paused while the island is open: then null).</summary>
    public IslandActivity? Current { get; private set; }

    public int WaitingCount => _waiting.Count;

    /// <summary>
    /// Adds an activity. Returns true when <see cref="Current"/> changed (or was
    /// replaced by a newer one of its kind): show it and restart its timer.
    /// </summary>
    public bool Push(IslandActivity activity, long now, bool islandOpen)
    {
        if (Current is not null && Current.Kind == activity.Kind)
        {
            Current = activity; // Same kind on screen: update it in place.
            return true;
        }
        _waiting.RemoveAll(w => w.Activity.Kind == activity.Kind);
        if (islandOpen)
        {
            _waiting.Add((activity, now)); // Shown when the island closes.
            return false;
        }
        if (Current is null)
        {
            Current = activity;
            return true;
        }
        if (activity.Priority > Current.Priority)
        {
            _waiting.Add((Current, now)); // Interrupted: resumes later.
            Current = activity;
            return true;
        }
        _waiting.Add((activity, now));
        return false;
    }

    /// <summary>The current one is done: picks the most important waiting one (oldest first on a tie).</summary>
    public IslandActivity? Next(long now)
    {
        _waiting.RemoveAll(w => now - w.QueuedAt > MaxWaitMs);
        Current = null;
        if (_waiting.Count == 0)
        {
            return null;
        }
        int best = 0;
        for (int i = 1; i < _waiting.Count; i++)
        {
            if (_waiting[i].Activity.Priority > _waiting[best].Activity.Priority)
            {
                best = i;
            }
        }
        Current = _waiting[best].Activity;
        _waiting.RemoveAt(best);
        return Current;
    }

    /// <summary>The island opened: the current activity waits at the front, without its effect replaying.</summary>
    public void Pause(long now)
    {
        if (Current is not null)
        {
            if (!Current.DismissOnOpen)
            {
                _waiting.Insert(0, (Current with { ChargingEffect = false }, now));
            }
            Current = null;
        }
        _waiting.RemoveAll(w => w.Activity.DismissOnOpen);
    }

    /// <summary>Takes the waiting activity of <paramref name="kind"/> away (one dealt with while the island was open).</summary>
    public void Drop(string kind) => _waiting.RemoveAll(w => w.Activity.Kind == kind);

    public void Clear()
    {
        _waiting.Clear();
        Current = null;
    }
}
