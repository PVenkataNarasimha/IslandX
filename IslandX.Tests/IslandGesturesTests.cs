using IslandX.Core;

namespace IslandX.Tests;

public sealed class IslandGesturesTests
{
    [Fact]
    public void A_wheel_notch_is_two_percent_and_touchpad_parts_add_up()
    {
        var g = new IslandGestures();
        Assert.Equal(2, g.Volume(1));
        Assert.Equal(-4, g.Volume(-2));
        Assert.Equal(0, g.Volume(0.3)); // 0.6 of a percent: kept.
        Assert.Equal(1, g.Volume(0.3)); // 1.2 now.
    }

    [Theory]
    [InlineData(50, 2, 52)]
    [InlineData(99, 2, 100)]
    [InlineData(1, -2, 0)]
    public void Volume_stays_between_0_and_100(int level, int add, int expected) =>
        Assert.Equal(expected, IslandGestures.Clamp(level, add));

    [Fact]
    public void A_swipe_skips_once_however_long_it_goes_on()
    {
        var g = new IslandGestures();
        Assert.Equal(0, g.Swipe(1, 0));
        Assert.Equal(1, g.Swipe(1.2, 50));
        Assert.Equal(0, g.Swipe(3, 100));
        Assert.Equal(0, g.Swipe(3, 400)); // Still the same swipe: no pause.
        Assert.Equal(-1, g.Swipe(-2.5, 400 + IslandGestures.SwipeGapMs + 1));
    }

    [Fact]
    public void A_small_sideways_scroll_is_no_swipe_and_is_forgotten_after_a_pause()
    {
        var g = new IslandGestures();
        Assert.Equal(0, g.Swipe(1.5, 0));
        Assert.Equal(0, g.Swipe(1.5, 1000)); // The first part was forgotten.
    }

    [Fact]
    public void Arrows_move_one_page_and_stop_at_the_ends()
    {
        string[] pages = ["Home", "Music", "Notes"];
        Assert.Equal("Music", PageKeys.Move(pages, "Home", 1));
        Assert.Equal("Home", PageKeys.Move(pages, "Home", -1));
        Assert.Equal("Notes", PageKeys.Move(pages, "Notes", 1));
        Assert.Equal("Units", PageKeys.Move(pages, "Units", 1)); // Not in the dock: stays.
    }

    [Fact]
    public void Ctrl_and_a_number_opens_that_page_if_there_is_one()
    {
        string[] pages = ["Home", "Music", "Notes"];
        Assert.Equal("Notes", PageKeys.Number(pages, "Home", 3));
        Assert.Equal("Home", PageKeys.Number(pages, "Home", 4));
    }

    [Fact]
    public void The_theme_follows_the_system_only_when_asked()
    {
        var s = new IslandSettings();
        Assert.Null(ThemePresets.ForMode(s, systemLight: true));
        s.ThemeFollowsSystem = true;
        Assert.Equal("macOS Light", ThemePresets.ForMode(s, systemLight: true)?.Name);
        Assert.Null(ThemePresets.ForMode(s, systemLight: false)); // Midnight is on already.
    }

    [Fact]
    public void A_theme_picked_while_following_is_kept_for_the_current_mode()
    {
        var s = new IslandSettings { ThemeFollowsSystem = true };
        ThemePresets.Picked(s, "Graphite", systemLight: false);
        Assert.Equal("Graphite", s.DarkTheme);
        Assert.Equal("macOS Light", s.LightTheme);
        s.ThemeFollowsSystem = false;
        ThemePresets.Picked(s, "Ember", systemLight: false);
        Assert.Equal("Graphite", s.DarkTheme);
    }

    [Fact]
    public void Unknown_light_and_dark_theme_names_go_back_to_the_defaults()
    {
        var s = new IslandSettings { LightTheme = "Nope", DarkTheme = "graphite" }.Normalize();
        Assert.Equal("macOS Light", s.LightTheme);
        Assert.Equal("Graphite", s.DarkTheme);
    }

    [Fact]
    public void The_welcome_tour_has_three_cards_and_names_the_shortcut()
    {
        var cards = WelcomeTour.Cards(windows: true, "Ctrl+Alt+I");
        Assert.Equal(3, cards.Count);
        Assert.Contains("Ctrl+Alt+I", cards[0].Text);
        Assert.DoesNotContain("press", WelcomeTour.Cards(windows: false, "")[0].Text);
        Assert.Contains("top bar", WelcomeTour.Cards(windows: false, "")[1].Text);
    }
}
