namespace IslandX.Core;

/// <summary>
/// Notices distracting apps during a Pomodoro focus round: counts each time one comes
/// to the front, and says when to nudge (at most once per <see cref="Cooldown"/>).
/// </summary>
public sealed class FocusGuard
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(2);

    DateTimeOffset? _lastNudge;

    /// <summary>Times a distracting app came to the front in this round.</summary>
    public int Distractions { get; private set; }

    /// <summary>
    /// A window of <paramref name="process"/> (e.g. "youtube.exe") came to the front.
    /// Returns true when the island should nudge.
    /// </summary>
    public bool OnForeground(string process, IReadOnlyCollection<string> distracting, bool focusing, DateTimeOffset now) =>
        OnDistraction(process.Length > 0 && distracting.Contains(process, StringComparer.OrdinalIgnoreCase), focusing, now);

    /// <summary>Something came to the front: a distracting app or site, or not. Returns true when the island should nudge.</summary>
    public bool OnDistraction(bool distracting, bool focusing, DateTimeOffset now)
    {
        if (!focusing || !distracting)
        {
            return false;
        }
        Distractions++;
        if (_lastNudge is { } last && now - last < Cooldown)
        {
            return false;
        }
        _lastNudge = now;
        return true;
    }

    /// <summary>A new round (or none): start counting again.</summary>
    public void Reset()
    {
        Distractions = 0;
        _lastNudge = null;
    }

    /// <summary>"No distractions", "1 distraction", "3 distractions".</summary>
    public static string Summary(int count) => count switch
    {
        0 => "No distractions",
        1 => "1 distraction",
        _ => $"{count} distractions",
    };
}
