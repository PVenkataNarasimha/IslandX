using IslandX.Core;
using Xunit;

namespace IslandX.Tests;

public class PlacingTests
{
    static readonly FreeArea Screen = new(0, 0, 1920, 1032); // A taskbar at the bottom.
    const double W = 200, H = 36, OpenW = 720, OpenH = 456;

    static (double X, double Y) Closed(IslandPlace p, double topGap = 8) => Placing.Locate(p, Screen, W, H, H, topGap);

    static (double X, double Y) Open(IslandPlace p, double topGap = 8) => Placing.Locate(p, Screen, OpenW, OpenH, H, topGap);

    [Fact]
    public void InTheMiddle_ItIsWhereItWasDropped_AndGrowsDown()
    {
        var place = Placing.At(700, 300, Screen, W, H);
        Near((600, 282), Closed(place));
        Near((340, 282), Open(place));
    }

    [Fact]
    public void InTheLowerHalf_ItGrowsUp()
    {
        var place = Placing.At(700, 800, Screen, W, H);
        Near((600, 782), Closed(place));
        Near((340, 818 - OpenH), Open(place)); // Its bottom edge stays.
    }

    [Theory]
    [InlineData(110, 300, 0)]
    [InlineData(-50, 300, 0)]
    [InlineData(1815, 300, 1)]
    [InlineData(970, 300, 0.5)]
    public void NearASideOrTheMiddle_ItSnaps(double x, double y, double place) => Assert.Equal(place, Placing.At(x, y, Screen, W, H).X);

    [Fact]
    public void AtTheEdges_AGapStaysFree()
    {
        Near((8, 1032 - 8 - H), Closed(new(0, 1)));
        Near((1920 - 8 - W, 8), Closed(new(1, 0)));
        Near((1920 - 8 - W, 0), Closed(new(1, 0), topGap: 0)); // A notch.
    }

    [Fact]
    public void TheTopMiddle_IsHome()
    {
        Assert.True(Placing.At(955, 20, Screen, W, H).IsHome);
        Assert.False(Placing.At(700, 20, Screen, W, H).IsHome);
        Assert.False(Placing.At(955, 200, Screen, W, H).IsHome);
    }

    /// <summary>The window is as large as the open island and doesn't move while it opens, so every size has to be within it.</summary>
    [Fact]
    public void Everywhere_EverySizeIsOnTheScreen_AndWithinTheLargest()
    {
        foreach (var area in new[] { Screen, new FreeArea(0, 0, 1280, 672), new FreeArea(60, 0, 1100, 600) })
        {
            for (double px = 0; px <= 1; px += 0.05)
            {
                for (double py = 0; py <= 1; py += 0.05)
                {
                    var place = new IslandPlace(px, py);
                    var (ox, oy) = Placing.Locate(place, area, OpenW, OpenH, H, 8);
                    for (double f = 0; f <= 1; f += 0.1)
                    {
                        double w = W + f * (OpenW - W), h = H + f * (OpenH - H);
                        var (x, y) = Placing.Locate(place, area, w, h, H, 8);
                        Assert.True(x >= area.Left + 8 - 1e-6 && y >= area.Top + 8 - 1e-6 && x + w <= area.Right - 8 + 1e-6 && y + h <= area.Bottom - 8 + 1e-6, $"{place} {f}");
                        Assert.True(x >= ox - 1e-6 && y >= oy - 1e-6 && x + w <= ox + OpenW + 1e-6 && y + h <= oy + OpenH + 1e-6, $"{place} {f}");
                    }
                }
            }
        }
    }

    [Fact]
    public void AScreenTooSmall_ShowsItsTopLeft()
    {
        Near((8, 8), Placing.Locate(new(0.7, 0.9), new(0, 0, 600, 300), OpenW, OpenH, H, 8));
        Assert.True(Placing.At(10, 10, default, W, H).IsHome);
    }

    [Fact]
    public void Settings_KeepThePlace_AndForgetItAtHome()
    {
        var s = new IslandSettings { Anchor = Anchor.Left, OffsetX = 30 };
        Assert.True(s.IsMoved);
        s.MoveTo(new(0.25, 0.75), s.Monitor);
        var read = IslandJson.Clone(s);
        Assert.Equal(new IslandPlace(0.25, 0.75), read.Place);
        Assert.Equal((Anchor.Center, 0), (read.Anchor, read.OffsetX));
        read.MoveTo(new(0.5, 0), read.Monitor);
        Assert.False(read.IsMoved);
        Assert.Null(read.Place);

        Assert.Equal(new IslandPlace(1, 0), new IslandSettings { Place = new(7, -2) }.Normalize().Place);
        Assert.Equal(new IslandPlace(0.5, 0), new IslandSettings { Place = new(double.NaN, double.NaN) }.Normalize().Place);
    }

    [Theory]
    [InlineData(IslandSettings.PrimaryMonitor)]
    [InlineData(IslandSettings.ActiveMonitor)]
    [InlineData("second")]
    public void DraggedToAnotherScreen_ResetGoesBackToTheChosenOne(string chosen)
    {
        var s = new IslandSettings { Monitor = chosen };
        s.MoveTo(new(0.5, 0), "third"); // To the top middle there: moved all the same.
        s = IslandJson.Clone(s).Normalize();
        Assert.Equal((chosen, "third", true), (s.Monitor, s.Screen, s.IsMoved));
        s.MoveTo(new(0.2, 0.9), "fourth");
        Assert.Equal((chosen, "fourth"), (s.Monitor, s.Screen));
        s.ResetPlace();
        Assert.Equal((chosen, chosen, false), (s.Monitor, s.Screen, s.IsMoved));
    }

    [Fact]
    public void AnotherDisplayChosenInSettings_EndsTheDraggedOne()
    {
        var s = new IslandSettings();
        s.MoveTo(new(0.2, 0.9), "second");
        s.Monitor = "third";
        Assert.Equal("third", s.Screen);
        Assert.Null(s.Normalize().DraggedTo);
    }

    [Fact]
    public void AnOlderFile_CanDrag()
    {
        var s = new IslandSettings { SettingsVersion = 5, AllowDrag = false };
        Assert.True(s.Migrate());
        Assert.True(s.AllowDrag);
        s.AllowDrag = false;
        Assert.False(s.Migrate()); // Turned off later, it stays off.
        Assert.False(s.AllowDrag);
    }

    static void Near((double X, double Y) want, (double X, double Y) have)
    {
        Assert.Equal(want.X, have.X, 6);
        Assert.Equal(want.Y, have.Y, 6);
    }
}

public class FloatingEdgeLightTests
{
    /// <summary>All around an island that floats: from the top's middle to the left, without a gap, and back.</summary>
    [Theory]
    [InlineData(200, 36, 18)]
    [InlineData(680, 340, 34)]
    public void TheOutline_GoesAllAround(double w, double h, double r)
    {
        double length = EdgeLightTrack.Length(w, h, r, 3, floats: true);
        Assert.Equal(2 * (w - 2 * r) + 2 * (h - 2 * r) + 2 * Math.PI * (r - 3), length, 6);
        (double X, double Y) At(double s) => EdgeLightTrack.At(s, w, h, r, 3, floats: true);
        Near(w / 2, 3, At(0));
        Near(w / 2, h - 3, At(length / 2));
        Near(w / 2, 3, At(length));
        Assert.True(At(length * 0.25).X < w / 2 && At(length * 0.75).X > w / 2); // The left side first.
        for (double s = 1; s <= length; s++)
        {
            var (a, b) = (At(s - 1), At(s));
            Assert.InRange(Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)), 0.9, 1.001);
        }
    }

    static void Near(double x, double y, (double X, double Y) have)
    {
        Assert.Equal(x, have.X, 6);
        Assert.Equal(y, have.Y, 6);
    }
}
