namespace IslandX.Core;

/// <summary>Glasses of water today (water.json). A new day starts at zero.</summary>
public sealed class WaterDay
{
    public DateOnly Date { get; set; }
    public int Glasses { get; set; }

    /// <summary>Today's count (0 when the saved day is an older one).</summary>
    public int Today(DateOnly today) => Date == today ? Math.Clamp(Glasses, 0, 99) : 0;

    /// <summary>Adds (or with a negative step, removes) a glass for today.</summary>
    public void Add(DateOnly today, int step = 1)
    {
        Glasses = Math.Clamp(Today(today) + step, 0, 99);
        Date = today;
    }
}
