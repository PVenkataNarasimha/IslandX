using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Tests;

public class LinuxDesktopTests
{
    [Theory]
    [InlineData("Ctrl+Alt+M", "<Control><Alt>m")]
    [InlineData("Win+Shift+F5", "<Shift><Super>F5")]
    [InlineData("Ctrl+Space", "<Control>space")]
    [InlineData("Alt+7", "<Alt>7")]
    public void Gnome_keys_go_both_ways(string ours, string gnome)
    {
        Assert.True(Hotkey.TryParse(ours, out var hotkey));
        Assert.Equal(gnome, GnomeKeys.FromHotkey(hotkey));
        Assert.Equal(hotkey, GnomeKeys.ToHotkey(gnome));
    }

    [Fact]
    public void Gnome_keys_IslandX_has_no_name_for()
    {
        Assert.Equal("Ctrl+Alt+T", GnomeKeys.ToHotkey("<Primary><Alt>t")?.ToString());
        Assert.Null(GnomeKeys.ToHotkey("XF86AudioPlay"));
        Assert.Null(GnomeKeys.ToHotkey(""));
    }

    [Fact]
    public void Gsettings_lists()
    {
        Assert.Empty(GnomeKeys.Texts("@as []\n"));
        Assert.Equal(["/a/", "/b/"], GnomeKeys.Texts("['/a/', '/b/']\n"));
        Assert.Equal(["it's", "a \"b\" \\"], GnomeKeys.Texts("""["it's", 'a "b" \\']"""));
        string[] texts = ["/a/", "it's", "back\\slash"];
        Assert.Equal(texts, GnomeKeys.Texts(GnomeKeys.List(texts)));
        Assert.Equal("[]", GnomeKeys.List([]));
    }

    const string Sources = "0\talsa_output.pci.monitor\tmodule\ts16le\tIDLE\n1\talsa_input.pci\tmodule\ts16le\tRUNNING\n";

    static string Output(string source, string corked, string properties) =>
        $"{{\"index\":5,\"source\":{source},\"corked\":{corked},\"properties\":{{{properties}}}}}";

    [Theory]
    [InlineData("1", "false", "\"application.name\":\"Firefox\"", "Firefox")]
    [InlineData("1", "false", "\"application.name\":\"Google Chrome input\"", "Google Chrome")]
    [InlineData("1", "false", "\"application.name\":\"WEBRTC VoiceEngine\",\"application.process.binary\":\"discord\"", "Discord")]
    [InlineData("1", "true", "\"application.name\":\"Firefox\"", null)] // Paused.
    [InlineData("0", "false", "\"application.name\":\"OBS\"", null)] // The speakers' sound.
    [InlineData("1", "false", "\"application.name\":\"Volume\",\"media.name\":\"Peak detect\"", null)]
    [InlineData("1", "false", "", null)]
    public void Who_records(string source, string corked, string properties, string? app) =>
        Assert.Equal(app is null ? [] : [app], Recorders.Read($"[{Output(source, corked, properties)}]", Sources));

    [Fact]
    public void Nobody_records_when_pactl_has_no_answer()
    {
        Assert.Empty(Recorders.Read("", ""));
        Assert.Empty(Recorders.Read("Connection refused", ""));
        Assert.Empty(Recorders.Read("{}", ""));
        Assert.True(Recorders.IsEvent("Event 'new' on source-output #12"));
        Assert.True(Recorders.IsEvent("Event 'change' on source #1"));
        Assert.False(Recorders.IsEvent("Event 'new' on sink-input #12"));
    }

    [Theory]
    [InlineData("Tom &amp; Ann", "Tom & Ann")]
    [InlineData("<b>New</b> mail <a href=\"https://x\">open</a>", "New mail open")]
    [InlineData("2 < 3 and a<c", "2 < 3 and a<c")]
    public void Notification_text_without_html(string sent, string shown) => Assert.Equal(shown, NotificationText.Plain(sent));

    // Calendars

    static readonly DateTimeOffset From = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero), To = From.AddDays(7);

    static List<CalendarEvent> Events(params string[] lines) => IcsEvents.Read($"BEGIN:VEVENT\r\nUID:1\r\n{string.Join("\r\n", lines)}\r\nEND:VEVENT", From, To);

    [Fact]
    public void A_single_event()
    {
        var e = Assert.Single(Events("SUMMARY:Plan\\, review", "DTSTART:20261215T090000Z", "DTEND:20261215T093000Z", "LOCATION:https://meet.google.com/abc", "DESCRIPTION:Bring notes"));
        Assert.Equal(("Plan, review", TimeSpan.FromMinutes(30), false, "Bring notes"), (e.Subject, e.Duration, e.AllDay, e.Details));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero), e.Start);
        Assert.Equal("Meet", MeetingLink.Find(e)?.Service);
    }

    [Theory]
    [InlineData("Europe/Paris")]
    [InlineData("/freeassociation.sourceforge.net/Europe/Paris")] // As Ubuntu's calendar writes it.
    [InlineData("/freeassociation.sourceforge.net/Tzfile/Europe/Paris")]
    public void A_time_zone(string zone)
    {
        var e = Assert.Single(Events("SUMMARY:Call", $"DTSTART;TZID={zone}:20261215T100000", $"DTEND;TZID={zone}:20261215T110000"));
        Assert.Equal(new DateTime(2026, 12, 15, 9, 0, 0), e.Start.UtcDateTime);
    }

    [Fact]
    public void Days_are_where_the_user_is()
    {
        var e = Assert.Single(Events("SUMMARY:Off", "DTSTART;VALUE=DATE:20261216", "DTEND;VALUE=DATE:20261218"));
        Assert.True(e.AllDay);
        Assert.Equal((new DateTime(2026, 12, 16), TimeSpan.FromDays(2)), (e.Start.LocalDateTime, e.Duration));
        Assert.Single(Events("SUMMARY:One day", "DTSTART;VALUE=DATE:20261216")); // Without an end it lasts that day.
    }

    [Fact]
    public void An_event_that_began_long_before_still_lasts() =>
        Assert.Single(Events("SUMMARY:Leave", "DTSTART;VALUE=DATE:20260901", "DTEND;VALUE=DATE:20270301"));

    [Fact]
    public void Repeats_with_one_left_out_and_one_moved()
    {
        var events = IcsEvents.Read("""
            BEGIN:VCALENDAR
            VERSION:2.0
            BEGIN:VEVENT
            UID:stand-up
            SUMMARY:Stand-up
            DTSTART:20260105T090000Z
            DTEND:20260105T091500Z
            RRULE:FREQ=DAILY
            EXDATE:20261216T090000Z
            END:VEVENT
            BEGIN:VEVENT
            UID:stand-up
            SUMMARY:Stand-up, later
            RECURRENCE-ID:20261217T090000Z
            DTSTART:20261217T150000Z
            DTEND:20261217T151500Z
            END:VEVENT
            END:VCALENDAR
            """, From, To);
        Assert.Equal([14, 15, 17, 18, 19, 20], events.Select(e => e.Start.UtcDateTime.Day));
        Assert.Equal((15, "Stand-up, later"), (events[2].Start.UtcDateTime.Hour, events[2].Subject));
    }

    [Fact]
    public void Nothing_outside_the_days_or_cancelled()
    {
        Assert.Empty(Events("SUMMARY:Before", "DTSTART:20261213T090000Z", "DTEND:20261213T100000Z"));
        Assert.Empty(Events("SUMMARY:After", "DTSTART:20261221T000000Z", "DTEND:20261221T010000Z"));
        Assert.Empty(Events("SUMMARY:Off", "STATUS:CANCELLED", "DTSTART:20261215T090000Z", "DTEND:20261215T100000Z"));
    }
}

public sealed class CameraUsersTests
{
    [Theory]
    [InlineData(new string[0], null)]
    [InlineData(new[] { "wireplumber" }, null)]                  // Only listing the cameras.
    [InlineData(new[] { "pipewire" }, "")]                        // Some app, through PipeWire.
    [InlineData(new[] { "firefox-bin", "pipewire" }, "Firefox")]
    [InlineData(new[] { "zoom", "chrome", "chrome" }, "Chrome, Zoom")]
    [InlineData(new[] { " cheese\n" }, "Cheese")]
    public void Names_who_uses_the_camera(string[] programs, string? expected) =>
        Assert.Equal(expected, CameraUsers.Name(programs));
}
