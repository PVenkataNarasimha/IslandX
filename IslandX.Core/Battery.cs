namespace IslandX.Core;

/// <summary>What the closed island shows while the battery charges or runs low.</summary>
public enum BatteryCompactStyle { Off, Dot, Percent }

/// <summary>
/// One reading of the power status (from GetSystemPowerStatus).
/// <paramref name="Percent"/> and <paramref name="SecondsLeft"/> are -1 when unknown.
/// </summary>
public readonly record struct BatteryState(bool HasBattery, bool AcOnline, bool Charging, bool Saver, int Percent, int SecondsLeft)
{
    public static readonly BatteryState None = new(false, true, false, false, -1, -1);

    /// <summary>0 = fine (or plugged in), 1 = low, 2 = critically low. Ported from the C++ island.</summary>
    public int LowLevel(int lowPercent, int criticalPercent) =>
        !HasBattery || AcOnline || Percent < 0 ? 0
        : Percent <= criticalPercent ? 2
        : Percent <= lowPercent ? 1
        : 0;

    public string StatusText
    {
        get
        {
            if (!HasBattery)
            {
                return "AC power";
            }
            if (Charging)
            {
                return "Charging";
            }
            if (AcOnline)
            {
                return Percent >= 99 ? "Fully charged" : "Plugged in";
            }
            if (SecondsLeft > 0)
            {
                int h = SecondsLeft / 3600, m = SecondsLeft % 3600 / 60;
                return h > 0 ? $"{h} h {m} min left" : $"{m} min left";
            }
            return Saver ? "Battery saver" : "On battery";
        }
    }
}
