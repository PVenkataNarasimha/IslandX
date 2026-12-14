using IslandX.Core;

namespace IslandX.Tests;

public class CallClockTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TimesFromStart_AndEndsAfterGrace()
    {
        var clock = new CallClock();
        Assert.Null(clock.Current(T0, out _));
        clock.Started(@"C:\Zoom\Zoom.exe", T0);
        Assert.Equal((@"C:\Zoom\Zoom.exe", TimeSpan.FromMinutes(5)), clock.Current(T0.AddMinutes(5), out var ended));
        Assert.Null(ended);

        clock.Stopped(@"C:\Zoom\Zoom.exe", T0.AddMinutes(10));
        Assert.NotNull(clock.Current(T0.AddMinutes(10).AddSeconds(2), out ended)); // Still within grace.
        Assert.Null(ended);
        Assert.Null(clock.Current(T0.AddMinutes(10) + CallClock.Grace, out ended));
        Assert.Equal((@"C:\Zoom\Zoom.exe", TimeSpan.FromMinutes(10)), ended); // Length up to the stop, not the grace.
        Assert.False(clock.Any);
    }

    [Fact]
    public void StartingAgainWithinGrace_ContinuesTheCall()
    {
        var clock = new CallClock();
        clock.Started("teams.exe", T0);
        clock.Stopped("teams.exe", T0.AddMinutes(3));
        clock.Started("TEAMS.EXE", T0.AddMinutes(3).AddSeconds(1)); // Case ignored.
        Assert.Equal(TimeSpan.FromMinutes(20), clock.Current(T0.AddMinutes(20), out var ended)!.Value.Elapsed);
        Assert.Null(ended);
    }

    [Fact]
    public void SeveralApps_ShowsTheFirst_ThenTheNext()
    {
        var clock = new CallClock();
        clock.Started("zoom.exe", T0);
        clock.Started("discord.exe", T0.AddMinutes(1));
        Assert.Equal("zoom.exe", clock.Current(T0.AddMinutes(2), out _)!.Value.App);
        clock.Stopped("zoom.exe", T0.AddMinutes(2));
        var now = T0.AddMinutes(2) + CallClock.Grace;
        Assert.Equal(("discord.exe", now - T0.AddMinutes(1)), clock.Current(now, out var ended));
        Assert.Equal("zoom.exe", ended!.Value.App);
    }

    [Fact]
    public void StopWithoutStart_IsIgnored()
    {
        var clock = new CallClock();
        clock.Stopped("obs64.exe", T0); // Recording since before IslandX watched.
        Assert.Null(clock.Current(T0.AddMinutes(1), out var ended));
        Assert.Null(ended);
    }

    [Fact]
    public void StopAllExcept_EndsCallsNoLongerRecording()
    {
        var clock = new CallClock();
        clock.Started("zoom.exe", T0);
        clock.Started("discord.exe", T0);
        clock.StopAllExcept(["ZOOM.EXE"], T0.AddMinutes(1));
        Assert.Equal("zoom.exe", clock.Current(T0.AddMinutes(1) + CallClock.Grace, out var ended)!.Value.App);
        Assert.Equal("discord.exe", ended!.Value.App);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(65, "1:05")]
    [InlineData(3599, "59:59")]
    [InlineData(3729, "1:02:09")]
    [InlineData(-5, "0:00")]
    public void Format_MinutesThenHours(int seconds, string text) =>
        Assert.Equal(text, CallClock.Format(TimeSpan.FromSeconds(seconds)));
}
