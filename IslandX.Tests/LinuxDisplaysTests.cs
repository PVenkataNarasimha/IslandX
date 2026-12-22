using IslandX.Core;

namespace IslandX.Tests;

public sealed class LinuxDisplaysTests
{
    static DisplayMode Mode(int w, int h, double hz, bool current = false, bool preferred = false, double scale = 1) =>
        new($"{w}x{h}@{hz:0.000}", w, h, hz, scale, [1.0, 2.0], current, preferred);

    // As this laptop's screen: two modes near 60 Hz, one at 40 Hz, and smaller sizes.
    static readonly DisplayOutput Laptop = new("eDP-1", "Built-in display", true,
        [Mode(1920, 1080, 60.003, current: true, preferred: true), Mode(1920, 1080, 59.934), Mode(1920, 1080, 40.002), Mode(1280, 720, 59.855)]);

    static readonly DisplayOutput Monitor = new("HDMI-1", "Dell 27\"", false,
        [Mode(2560, 1440, 144, current: true, preferred: true), Mode(2560, 1440, 60), Mode(1920, 1080, 60)]);

    [Fact]
    public void RefreshRates_OnePerHertzAtTheCurrentSize()
    {
        var rates = LinuxDisplays.RefreshRates(Laptop);
        Assert.Equal([new RefreshChoice(60, "1920x1080@60.003", true), new RefreshChoice(40, "1920x1080@40.002", false)], rates);
    }

    [Fact]
    public void OneScreen_NoArrangements()
    {
        var state = new DisplayState(1, [Laptop], [new LogicalDisplay(0, 0, 1, 0, true, ["eDP-1"])]);
        Assert.Empty(LinuxDisplays.Arrangements(state));
        Assert.Null(LinuxDisplays.ArrangementOf(state));
    }

    [Fact]
    public void WithMode_KeepsThePlaces()
    {
        var state = new DisplayState(7, [Laptop], [new LogicalDisplay(0, 0, 1, 0, true, ["eDP-1"])]);
        var place = Assert.Single(LinuxDisplays.WithMode(state, "eDP-1", "1920x1080@40.002"));
        Assert.Equal(new DisplayPlacement(0, 0, 1, 0, true, [("eDP-1", "1920x1080@40.002")]).Outputs, place.Outputs);
        Assert.True(place.Primary);
    }

    [Fact]
    public void Extend_SideBySideInLogicalPixels()
    {
        var state = new DisplayState(3, [Laptop, Monitor], [new LogicalDisplay(0, 0, 2, 0, true, ["eDP-1"])]);
        Assert.Equal(DisplayArrangement.BuiltInOnly, LinuxDisplays.ArrangementOf(state));
        var places = LinuxDisplays.Arrange(state, DisplayArrangement.Extend)!;
        Assert.Equal(2, places.Count);
        Assert.Equal((0, 2.0, true), (places[0].X, places[0].Scale, places[0].Primary));
        Assert.Equal(960, places[1].X); // 1920 at scale 2.
        Assert.Equal(("HDMI-1", "2560x1440@144.000"), places[1].Outputs[0]);
    }

    [Fact]
    public void Mirror_TheBiggestSizeBothHave()
    {
        var state = new DisplayState(3, [Laptop, Monitor], [new LogicalDisplay(0, 0, 1, 0, true, ["eDP-1"]), new LogicalDisplay(1920, 0, 1, 0, false, ["HDMI-1"])]);
        Assert.Equal(DisplayArrangement.Extend, LinuxDisplays.ArrangementOf(state));
        var place = Assert.Single(LinuxDisplays.Arrange(state, DisplayArrangement.Mirror)!);
        Assert.Equal([("eDP-1", "1920x1080@60.003"), ("HDMI-1", "1920x1080@60.000")], place.Outputs);
        Assert.Equal(DisplayArrangement.Mirror, LinuxDisplays.ArrangementOf(state with { Logical = [new LogicalDisplay(0, 0, 1, 0, true, ["eDP-1", "HDMI-1"])] }));
    }

    [Fact]
    public void ExternalOnly_TheMonitorAlone()
    {
        var state = new DisplayState(3, [Laptop, Monitor], [new LogicalDisplay(0, 0, 1, 0, true, ["eDP-1"]), new LogicalDisplay(1920, 0, 1, 0, false, ["HDMI-1"])]);
        var place = Assert.Single(LinuxDisplays.Arrange(state, DisplayArrangement.ExternalOnly)!);
        Assert.Equal([("HDMI-1", "2560x1440@144.000")], place.Outputs);
        Assert.True(place.Primary);
    }
}
