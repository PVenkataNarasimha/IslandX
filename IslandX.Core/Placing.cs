using System.Text.Json.Serialization;

namespace IslandX.Core;

/// <summary>
/// The screen the user dragged the island to, in place of the one chosen in Settings (<paramref name="From"/>).
/// Another choice there ends it.
/// </summary>
public sealed record DraggedScreen(string From, string To);

/// <summary>
/// Where the user dragged the island to: its middle while closed, as parts of the screen's free area (0 to 1), so it
/// fits every size and scale. 0 and 1 mean at that edge; Y = 0 is the top, where a notch grows out of the edge.
/// </summary>
public sealed record IslandPlace(double X, double Y)
{
    [JsonIgnore]
    public bool AtTop => Y <= 0;

    /// <summary>The top middle, where IslandX puts the island by itself.</summary>
    [JsonIgnore]
    public bool IsHome => AtTop && X == 0.5;

    public IslandPlace Normalize() => new(Values.Finite(X, 0.5, 0, 1), Values.Finite(Y, 0, 0, 1));
}

/// <summary>The part of a screen the island may be on, from the screen's top left corner, without its scale.</summary>
public readonly record struct FreeArea(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
}

/// <summary>Puts a dragged island on a screen, the same on every system.</summary>
public static class Placing
{
    /// <summary>Kept free between the island and the screen's edges.</summary>
    public const double Gap = 8;

    /// <summary>This near an edge or the middle, a dragged island goes there.</summary>
    public const double Pull = 14;

    /// <summary>
    /// The top left corner of an island that is <paramref name="w"/> by <paramref name="h"/> now. It grows out of its
    /// middle, down in the upper half of the screen and up in the lower one, and moves aside where it wouldn't fit.
    /// So for any size up to the largest, it lies within where the largest would be.
    /// </summary>
    /// <param name="closedH">Its height while closed.</param>
    /// <param name="topGap">Between the screen's top and an island that is there: none for a notch.</param>
    public static (double X, double Y) Locate(IslandPlace place, FreeArea area, double w, double h, double closedH, double topGap)
    {
        double x = Within(area.Left + place.X * area.Width - w / 2, area.Left + Gap, area.Right - Gap - w);
        if (place.AtTop)
        {
            return (x, area.Top + topGap);
        }
        double top = area.Top + Gap, bottom = area.Bottom - Gap;
        double y = Within(area.Top + place.Y * area.Height - closedH / 2, top, bottom - closedH);
        if (OpensUp(place))
        {
            y += closedH - h;
        }
        return (x, Within(y, top, bottom - h));
    }

    public static bool OpensUp(IslandPlace place) => place.Y >= 0.5;

    /// <summary>The place for a closed island whose middle is dragged to a point; near an edge or the middle, it is there.</summary>
    public static IslandPlace At(double middleX, double middleY, FreeArea area, double w, double h)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return new(0.5, 0);
        }
        double x = middleX - w / 2 < area.Left + Gap + Pull ? 0
            : middleX + w / 2 > area.Right - Gap - Pull ? 1
            : Math.Abs(middleX - (area.Left + area.Right) / 2) < Pull ? 0.5
            : (middleX - area.Left) / area.Width;
        double y = middleY - h / 2 < area.Top + Gap + Pull ? 0
            : middleY + h / 2 > area.Bottom - Gap - Pull ? 1
            : (middleY - area.Top) / area.Height;
        return new(x, y);
    }

    /// <summary>At the start when there is no room for both ends.</summary>
    static double Within(double value, double min, double max) => Math.Max(min, Math.Min(value, max));
}
