using IslandX.Core;

namespace IslandX.Tests;

public class PowerModeOverlaysTests
{
    [Fact]
    public void Overlay_RoundTripsEveryMode()
    {
        foreach (var mode in PowerModeOverlays.All)
        {
            Assert.Equal(mode, PowerModeOverlays.FromOverlay(PowerModeOverlays.ToOverlay(mode)));
        }
    }

    [Fact]
    public void Overlay_MatchesWindowsGuids()
    {
        // The GUIDs Windows Settings writes, checked on Windows 11 with PowerGetActualOverlayScheme.
        Assert.Equal(PowerMode.Balanced, PowerModeOverlays.FromOverlay(Guid.Empty));
        Assert.Equal(PowerMode.BestEfficiency, PowerModeOverlays.FromOverlay(new Guid("961CC777-2547-4F9D-8174-7D86181B8A7A")));
        Assert.Equal(PowerMode.BestPerformance, PowerModeOverlays.FromOverlay(new Guid("ded574b5-45a0-4f42-8737-46345c09c238")));
        Assert.Equal(Guid.Empty, PowerModeOverlays.ToOverlay(PowerMode.Balanced));
    }

    [Fact]
    public void Overlay_UnknownIsNoMode()
    {
        // Windows 10's old "Battery saver" slider position, and the Balanced plan's own GUID, are not modes.
        Assert.Null(PowerModeOverlays.FromOverlay(new Guid("3af9b8d9-7c97-431d-ad78-34a8bfea439f")));
        Assert.Null(PowerModeOverlays.FromOverlay(PowerModeOverlays.BalancedPlan));
    }

    [Fact]
    public void Modes_ListedInSettingsOrder()
    {
        Assert.Equal([PowerMode.BestEfficiency, PowerMode.Balanced, PowerMode.BestPerformance], PowerModeOverlays.All);
        Assert.Equal(["Best power efficiency", "Balanced", "Best performance"], PowerModeOverlays.All.Select(PowerModeOverlays.Name));
    }
}
