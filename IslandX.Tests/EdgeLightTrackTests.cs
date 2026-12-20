using IslandX.Core;

namespace IslandX.Tests;

public sealed class EdgeLightTrackTests
{
    const double W = 200, H = 40, R = 20, I = 1;

    static void Near((double X, double Y) expected, (double X, double Y) actual)
    {
        Assert.Equal(expected.X, actual.X, 3);
        Assert.Equal(expected.Y, actual.Y, 3);
    }

    [Fact]
    public void The_outline_runs_down_along_the_bottom_and_up()
    {
        double length = EdgeLightTrack.Length(W, H, R, I);
        Assert.Equal(2 * 20 + 160 + Math.PI * 19, length, 6);
        Near((I, 0), EdgeLightTrack.At(0, W, H, R, I));                       // Top left.
        Near((I, H - R), EdgeLightTrack.At(H - R, W, H, R, I));              // The bottom left corner starts.
        Near((W / 2, H - I), EdgeLightTrack.At(length / 2, W, H, R, I));     // Bottom middle.
        Near((W - I, 0), EdgeLightTrack.At(length, W, H, R, I));             // Top right.
        Near((W - I, 0), EdgeLightTrack.At(length + 50, W, H, R, I));        // Clamped.
    }

    [Fact]
    public void Corners_bigger_than_the_island_are_made_to_fit()
    {
        double length = EdgeLightTrack.Length(40, 10, 500, I);
        Assert.True(double.IsFinite(length) && length > 0);
        var mid = EdgeLightTrack.At(length / 2, 40, 10, 500, I);
        Assert.Equal(20, mid.X, 3);
    }

    [Fact]
    public void One_comet_enters_at_the_top_left_and_leaves_at_the_top_right()
    {
        double length = 100, pass = EdgeLightTrack.PassSeconds(EdgeLightSpeed.Normal);
        Assert.Empty(EdgeLightTrack.Frame(EdgeLightStyle.Comet, EdgeLightSpeed.Normal, 0, length).Lit);
        var (lit, brightness) = EdgeLightTrack.Frame(EdgeLightStyle.Comet, EdgeLightSpeed.Normal, pass / 2, length);
        var only = Assert.Single(lit);
        Assert.Equal(24, only.To - only.From, 6);
        Assert.Equal(1, brightness);
        Assert.DoesNotContain(EdgeLightTrack.Frame(EdgeLightStyle.Comet, EdgeLightSpeed.Normal, pass * 0.999999, length).Lit, l => l.To - l.From > 0.01); // Gone at the end.
    }

    [Fact]
    public void Twin_comets_meet_at_the_bottom_and_go_back()
    {
        double length = 100, pass = EdgeLightTrack.PassSeconds(EdgeLightSpeed.Fast);
        var (lit, _) = EdgeLightTrack.Frame(EdgeLightStyle.TwinComets, EdgeLightSpeed.Fast, pass, length);
        Assert.Equal(2, lit.Count);
        Assert.Equal((30.0, 50.0), lit[0]); // Left: its head at the middle.
        Assert.Equal((50.0, 70.0), lit[1]); // Right: the mirror.
        Assert.Empty(EdgeLightTrack.Frame(EdgeLightStyle.TwinComets, EdgeLightSpeed.Fast, 2 * pass, length).Lit);
    }

    [Fact]
    public void Breathe_lights_the_whole_outline_softly_to_fully()
    {
        double pass = EdgeLightTrack.PassSeconds(EdgeLightSpeed.Slow);
        var (lit, dim) = EdgeLightTrack.Frame(EdgeLightStyle.Breathe, EdgeLightSpeed.Slow, 0, 80);
        Assert.Equal((0.0, 80.0), Assert.Single(lit));
        Assert.Equal(0.15, dim, 6);
        Assert.Equal(1, EdgeLightTrack.Frame(EdgeLightStyle.Breathe, EdgeLightSpeed.Slow, pass, 80).Brightness, 6);
    }

    [Fact]
    public void A_showing_lasts_one_pass_or_there_and_back_then_fades()
    {
        Assert.Equal(3, EdgeLightTrack.ShowSeconds(EdgeLightStyle.Comet, EdgeLightSpeed.Normal));
        Assert.Equal(9, EdgeLightTrack.ShowSeconds(EdgeLightStyle.Breathe, EdgeLightSpeed.Slow));
        Assert.Equal(1, EdgeLightTrack.Fade(2, 3));
        Assert.Equal(0.5, EdgeLightTrack.Fade(3 + EdgeLightTrack.FadeSeconds / 2, 3), 6);
        Assert.Equal(0, EdgeLightTrack.Fade(10, 3));
    }
}
