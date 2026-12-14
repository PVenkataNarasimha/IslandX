namespace IslandX.Core;

/// <summary>Windows 11's three power modes (Settings > System > Power).</summary>
public enum PowerMode { BestEfficiency, Balanced, BestPerformance }

/// <summary>
/// The power-mode GUIDs Windows uses as "overlay schemes" on top of the Balanced power plan.
/// Balanced is the empty GUID: no overlay.
/// </summary>
public static class PowerModeOverlays
{
    public static readonly Guid BestEfficiencyOverlay = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    public static readonly Guid BestPerformanceOverlay = new("ded574b5-45a0-4f42-8737-46345c09c238");

    /// <summary>The Balanced power plan. Windows offers power modes only while it is the active plan.</summary>
    public static readonly Guid BalancedPlan = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    /// <summary>All modes, in the order Windows Settings lists them.</summary>
    public static readonly IReadOnlyList<PowerMode> All = [PowerMode.BestEfficiency, PowerMode.Balanced, PowerMode.BestPerformance];

    /// <summary>The mode an overlay GUID stands for; null for one Windows 11 doesn't offer (an OEM's or Windows 10's).</summary>
    public static PowerMode? FromOverlay(Guid overlay) =>
        overlay == Guid.Empty ? PowerMode.Balanced
        : overlay == BestEfficiencyOverlay ? PowerMode.BestEfficiency
        : overlay == BestPerformanceOverlay ? PowerMode.BestPerformance
        : null;

    public static Guid ToOverlay(PowerMode mode) => mode switch
    {
        PowerMode.BestEfficiency => BestEfficiencyOverlay,
        PowerMode.BestPerformance => BestPerformanceOverlay,
        _ => Guid.Empty,
    };

    /// <summary>The name Windows Settings shows.</summary>
    public static string Name(PowerMode mode) => mode switch
    {
        PowerMode.BestEfficiency => "Best power efficiency",
        PowerMode.BestPerformance => "Best performance",
        _ => "Balanced",
    };

    /// <summary>A short name for the tile.</summary>
    public static string ShortName(PowerMode mode) => mode switch
    {
        PowerMode.BestEfficiency => "Efficiency",
        PowerMode.BestPerformance => "Performance",
        _ => "Balanced",
    };
}
