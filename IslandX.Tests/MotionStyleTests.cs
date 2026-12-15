using IslandX.Core;

namespace IslandX.Tests;

public class MotionStyleTests
{
    [Fact]
    public void DefaultIsSmooth_AndEachStyleReadsBack()
    {
        Assert.Equal(MotionStyle.Smooth, new IslandSettings().MotionStyle);
        foreach (var style in Enum.GetValues<MotionStyle>())
        {
            var s = new IslandSettings { MotionStyle = style };
            Assert.Equal(style, s.Normalize().MotionStyle);
            Assert.Equal(style, IslandJson.Clone(s).MotionStyle); // Saved through its three values.
        }
    }

    [Fact]
    public void ValuesSetByHand_AreKept()
    {
        var s = new IslandSettings { AnimationSpeed = 1.7 };
        Assert.Null(s.MotionStyle);
        s.MotionStyle = null; // An empty choice in Settings changes nothing.
        Assert.Equal(1.7, s.AnimationSpeed);
        Assert.DoesNotContain("MotionStyle", System.Text.Json.JsonSerializer.Serialize(s, IslandJson.Options));
    }

    [Fact]
    public void Bouncy_StaysInsideTheWindow()
    {
        var s = new IslandSettings { MotionStyle = MotionStyle.Bouncy };
        // As IslandWindow.TuneSprings: the closed island (36 high) opens into the dashboard (456).
        var height = new Spring { Response = 0.46 / s.AnimationSpeed, Damping = 1 - 0.45 * s.Bounce / 100.0 };
        height.Snap(36);
        height.Target = 456;
        double top = 0;
        while (Spring.Advance(1 / 60.0, height))
        {
            top = Math.Max(top, height.Value);
        }
        Assert.InRange(top - 456, 12, 24); // Clearly bouncy; 24 is the smallest EffectMargin.
    }
}
