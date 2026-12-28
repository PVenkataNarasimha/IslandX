using IslandX.Core;

namespace IslandX.Tests;

public sealed class LinuxAppsTests
{
    [Theory]
    [InlineData("firefox_firefox.desktop", "firefox")]
    [InlineData("org.gnome.Nautilus.desktop", "org.gnome.nautilus")]
    [InlineData("com.discordapp.Discord.desktop", "com.discordapp.discord")]
    [InlineData("google-chrome.desktop", "google-chrome")]
    [InlineData(null, "")]
    public void Key_FromDesktopId(string? id, string key) => Assert.Equal(key, LinuxApps.Key(id));

    [Theory]
    [InlineData("com.discordapp.discord", "discord.exe", true)] // Kept from Windows.
    [InlineData("com.discordapp.discord", "discord", true)]
    [InlineData("google-chrome", "chrome", true)]
    [InlineData("firefox", "firefox", true)]
    [InlineData("org.gnome.nautilus", "discord", false)]
    [InlineData("", "discord", false)]
    [InlineData("google chrome", "chrome", true)] // A Mac's, by name.
    public void Matches_ByKeyOrWord(string key, string app, bool matches) => Assert.Equal(matches, LinuxApps.Matches(key, [app]));

    [Theory]
    [InlineData("firefox", true)]
    [InlineData("google-chrome", true)]
    [InlineData("microsoft-edge", true)]
    [InlineData("com.brave.browser", true)]
    [InlineData("safari", true)]
    [InlineData("google chrome", true)]
    [InlineData("microsoft edge", true)]
    [InlineData("org.gnome.nautilus", false)]
    public void IsBrowser(string key, bool browser) => Assert.Equal(browser, LinuxApps.IsBrowser(key));

    [Fact]
    public void SiteInTitle_AsOnWindows()
    {
        Assert.Equal("youtube", SiteMatch.InTitle("Cats - YouTube — Mozilla Firefox", ["youtube"]));
        Assert.Null(SiteMatch.InTitle("MyYouTuber — Mozilla Firefox", ["youtube"]));
    }
}
