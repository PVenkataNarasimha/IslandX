using IslandX.Core;

namespace IslandX.Tests;

public class ArtColorTests
{
    /// <summary>A picture made of blocks: so many pixels of each #RRGGBB.</summary>
    static byte[] Picture(params (int Count, string Color)[] blocks) =>
        [.. blocks.SelectMany(b => Enumerable.Repeat(Convert.ToInt32(b.Color[1..], 16), b.Count))
            .SelectMany(c => new[] { (byte)(c & 0xFF), (byte)(c >> 8 & 0xFF), (byte)(c >> 16 & 0xFF), (byte)255 })];

    [Fact]
    public void PicksTheVividColor_NotTheBackground()
    {
        Assert.Equal("#E02040", ArtColor.Pick(Picture((300, "#101010"), (200, "#F4F4F4"), (80, "#E02040"))));
        Assert.Equal("#20A0E0", ArtColor.Pick(Picture((100, "#20A0E0"), (40, "#E0A020"))));
    }

    [Fact]
    public void RedsOnBothSidesOfTheWheel_CountTogether()
    {
        // Hues 355 and 5 degrees: each alone is less than the green.
        string? picked = ArtColor.Pick(Picture((60, "#E02030"), (60, "#E03020"), (90, "#20E040")));
        Assert.StartsWith("#E0", picked);
    }

    [Fact]
    public void BlackAndWhiteCovers_GiveNone()
    {
        Assert.Null(ArtColor.Pick([]));
        Assert.Null(ArtColor.Pick(Picture((300, "#000000"), (200, "#FFFFFF"), (100, "#808488"))));
        Assert.Null(ArtColor.Pick(Picture((990, "#777777"), (10, "#FF0000")))); // A tiny dot isn't the cover's colour.
        Assert.Null(ArtColor.Pick([0, 0, 255, 0, 0, 0, 255, 0])); // See-through.
    }

    [Fact]
    public void Readable_OnEveryTheme()
    {
        foreach (var theme in ThemePresets.All())
        {
            foreach (string color in new[] { "#2A0A50", "#E02040", "#20E040", "#FFF040", "#0000FF", "#FFFFFF", "#000000" })
            {
                Assert.True(ArtColor.Contrast(ArtColor.Readable(color, theme.BackgroundColor), theme.BackgroundColor) >= 4.5, $"{color} on {theme.Name}");
            }
        }
        Assert.Equal("#20E040", ArtColor.Readable("#20E040", "#FF000000")); // Already readable: unchanged.
    }
}
