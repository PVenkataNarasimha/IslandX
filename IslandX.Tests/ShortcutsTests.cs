using IslandX.Core;
using Xunit;

namespace IslandX.Tests;

public class ShortcutsTests
{
    [Fact]
    public void Actions_HaveUniqueIdsAndNames()
    {
        Assert.Equal(Shortcuts.All.Count, Shortcuts.All.Select(a => a.Id).Distinct().Count());
        Assert.Equal(Shortcuts.All.Count, Shortcuts.All.Select(a => a.Name).Distinct().Count());
    }

    [Fact]
    public void NewActions_HaveNoKeysByDefault() => Assert.Empty(new IslandSettings().Shortcuts);

    [Fact]
    public void Normalize_KeepsKnownActionsInCanonicalForm()
    {
        var s = new IslandSettings
        {
            Shortcuts = new()
            {
                ["page.music"] = "alt+ctrl+m",
                ["mic.mute"] = "", // Turned off.
                ["water.add"] = "W", // No modifier: Windows can't register it.
                ["page.gone"] = "Ctrl+Alt+G", // An action from another version.
            },
        };
        s.Normalize();
        Assert.Equal(new Dictionary<string, string> { ["page.music"] = "Ctrl+Alt+M" }, s.Shortcuts);
    }

    [Fact]
    public void Shortcuts_SurviveASaveAndLoad()
    {
        var s = new IslandSettings { Shortcuts = new() { ["media.next"] = "Ctrl+Alt+F9" } };
        Assert.Equal("Ctrl+Alt+F9", IslandJson.Clone(s).Normalize().Shortcuts["media.next"]);
    }

    [Fact]
    public void Conflicts_NameEveryActionSharingKeys_InOrder()
    {
        var clashes = Shortcuts.Conflicts(
        [
            ("Open or close the island", "Ctrl+Alt+I"),
            ("Music", "Ctrl+Alt+M"),
            ("Notes", "alt+ctrl+i"), // Same keys, written differently.
            ("Mute", "Ctrl+Alt+M"),
            ("Water", ""),
            ("Focus", ""),
            ("Weather", "Ctrl+Alt+W"),
        ]);
        Assert.Equal(2, clashes.Count);
        Assert.Equal("Ctrl+Alt+I", clashes[0].Hotkey);
        Assert.Equal(["Open or close the island", "Notes"], clashes[0].Actions);
        Assert.Equal(["Music", "Mute"], clashes[1].Actions);
    }
}
