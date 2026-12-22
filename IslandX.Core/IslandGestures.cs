namespace IslandX.Core;

/// <summary>
/// Turns scrolling over the island into volume steps and sideways swipes into song skips. Amounts are in
/// wheel notches: a mouse wheel gives whole ones, a touchpad many small parts of one.
/// </summary>
public sealed class IslandGestures
{
    /// <summary>Volume percent per notch, as the volume keys.</summary>
    public const int VolumeStep = 2;

    /// <summary>Notches of sideways scrolling, in one go, that make a swipe.</summary>
    public const double SwipeNotches = 2;

    /// <summary>A pause this long ends a swipe; the next scrolling can make another.</summary>
    public const long SwipeGapMs = 450;

    double _volumeLeft, _swipe;
    long _lastSwipeMs = long.MinValue / 2;
    bool _swiped;

    /// <summary>The whole volume percent to add for this scroll (up is louder); parts of a step are kept for the next.</summary>
    public int Volume(double notchesUp)
    {
        _volumeLeft += notchesUp * VolumeStep;
        int whole = (int)Math.Truncate(_volumeLeft);
        _volumeLeft -= whole;
        return whole;
    }

    /// <summary>
    /// Feeds sideways scrolling (positive = towards the right) at a time in milliseconds. Returns +1 for the
    /// next song, -1 for the previous one, or 0. One swipe skips once, however long it goes on.
    /// </summary>
    public int Swipe(double notchesRight, long nowMs)
    {
        if (nowMs - _lastSwipeMs > SwipeGapMs)
        {
            _swipe = 0;
            _swiped = false;
        }
        _lastSwipeMs = nowMs;
        if (_swiped)
        {
            return 0;
        }
        _swipe += notchesRight;
        if (Math.Abs(_swipe) < SwipeNotches)
        {
            return 0;
        }
        _swiped = true;
        return Math.Sign(_swipe);
    }

    /// <summary>The new volume percent after adding a step, kept in 0–100.</summary>
    public static int Clamp(int level, int add) => Math.Clamp(level + add, 0, 100);
}

/// <summary>Moving between the dashboard's pages with the keyboard.</summary>
public static class PageKeys
{
    /// <summary>The page <paramref name="step"/> places from the current one among those shown; it stops at the ends.</summary>
    public static T Move<T>(IReadOnlyList<T> shown, T current, int step)
    {
        int at = IndexOf(shown, current);
        return shown.Count == 0 || at < 0 ? current : shown[Math.Clamp(at + step, 0, shown.Count - 1)];
    }

    /// <summary>The page for Ctrl and a number key (1 is the first page shown), or the current one when there is none.</summary>
    public static T Number<T>(IReadOnlyList<T> shown, T current, int number) =>
        number >= 1 && number <= shown.Count ? shown[number - 1] : current;

    static int IndexOf<T>(IReadOnlyList<T> list, T item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (EqualityComparer<T>.Default.Equals(list[i], item)) return i;
        }
        return -1;
    }
}

/// <summary>One card of the welcome tour shown on the first start.</summary>
public sealed record WelcomeCard(string Title, string Text);

/// <summary>The welcome tour: three short cards, the same everywhere but for where things are.</summary>
public static class WelcomeTour
{
    public static IReadOnlyList<WelcomeCard> Cards(bool windows, string openShortcut)
    {
        string shortcut = string.IsNullOrWhiteSpace(openShortcut) ? "" : $", or press {openShortcut}";
        return
        [
            new("Meet your island",
                $"It lives at the top of the screen. Point at it for a quick look and click it to open the dashboard{shortcut}. Then just type to find an app, a file or an answer. Music, timers and messages show up on it by themselves."),
            new("Make it yours",
                windows
                    ? "Right-click the island, or the IslandX icon by the clock, for Settings: themes, shape, motion and which messages appear."
                    : "Right-click the island, or click the IslandX icon in the top bar, for Settings: themes, motion and which messages appear."),
            new("Turn on what you need",
                windows
                    ? "Some features wait until you turn them on, such as the calendar, notifications on the island, the weather and clipboard history. Find them on the Features page of Settings."
                    : "Some features wait until you turn them on, such as the calendar, notifications on the island, the weather, clipboard history and the morning briefing. Find them in Settings."),
        ];
    }
}
