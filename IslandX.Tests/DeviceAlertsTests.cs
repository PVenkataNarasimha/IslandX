using IslandX.Core;

namespace IslandX.Tests;

public class DeviceAlertsTests
{
    [Fact]
    public void Sensor_DiffReportsStartedAndStopped()
    {
        var zoomCam = new SensorUse(Sensor.Camera, @"C:\Zoom\Zoom.exe");
        var zoomMic = new SensorUse(Sensor.Microphone, @"C:\Zoom\Zoom.exe");
        var teamsMic = new SensorUse(Sensor.Microphone, @"C:\Program Files\WindowsApps\MSTeams\ms-teams.exe");
        var (started, stopped) = SensorUsage.Diff(new HashSet<SensorUse> { zoomCam, zoomMic }, new HashSet<SensorUse> { zoomMic, teamsMic });
        Assert.Equal([teamsMic], started);
        Assert.Equal([zoomCam], stopped);
    }

    [Fact]
    public void Bluetooth_ReportsOnlyChanges()
    {
        var t = new ConnectionTracker();
        Assert.True(t.Set("a", "Buds", true));
        Assert.Null(t.Set("a", "Buds", true)); // No change.
        Assert.False(t.Set("a", "Buds", false));
    }

    [Fact]
    public void Bluetooth_DevicePairedTwiceCountsOnce()
    {
        // The same headphones over Bluetooth and Bluetooth LE: connected while either is.
        var t = new ConnectionTracker();
        Assert.True(t.Set("classic", "Buds", true));
        Assert.Null(t.Set("le", "Buds", true));
        Assert.Null(t.Set("classic", "Buds", false)); // LE still connected.
        Assert.False(t.Set("le", "Buds", false));
    }

    [Fact]
    public void Bluetooth_RemovingAConnectedDeviceDisconnectsIt()
    {
        var t = new ConnectionTracker();
        t.Set("a", "Mouse", true);
        Assert.Equal("Mouse", t.NameOf("a"));
        Assert.False(t.Remove("a"));
        Assert.Null(t.Remove("a")); // Already gone.
        Assert.Null(t.NameOf("a"));
    }

    [Fact]
    public void Bluetooth_IgnoresNamelessEndpoints() => Assert.Null(new ConnectionTracker().Set("x", " ", true));

    [Fact]
    public void Defaults_DeviceAlertsOnExceptLockKeys()
    {
        var s = new IslandSettings();
        Assert.True(s.BluetoothActivity);
        Assert.True(s.SensorActivity);
        Assert.True(s.ScreenshotActivity);
        Assert.False(s.LockKeysActivity);
    }

    static BatteryState Battery(int percent, bool plugged) => new(true, plugged, plugged, false, percent, -1);

    [Theory]
    [InlineData(79, true, 80, true, 80, true)] // Charging up to the level: tell.
    [InlineData(99, true, 100, true, 100, true)]
    [InlineData(80, true, 81, true, 80, false)] // Already past it.
    [InlineData(79, false, 80, true, 80, false)] // Plugged in just now: the level was already there.
    [InlineData(79, true, 80, false, 80, false)] // Unplugged.
    [InlineData(-1, true, 80, true, 80, false)] // Unknown before.
    public void Charged_OnlyWhenChargingReachesTheLevel(int before, bool pluggedBefore, int now, bool pluggedNow, int target, bool tell) =>
        Assert.Equal(tell, Battery(now, pluggedNow).ReachedCharge(Battery(before, pluggedBefore), target));

    [Fact]
    public void Online_ReportsChangesAfterTheFirstReading()
    {
        var t = new OnlineTracker();
        Assert.Null(t.Report(true)); // The starting point.
        Assert.Null(t.Report(true));
        Assert.False(t.Report(false));
        Assert.True(t.Report(true));
    }

    [Fact]
    public void Online_QuietAfterWakeKeepsTheStateWithoutReporting()
    {
        var t = new OnlineTracker();
        t.Report(true);
        Assert.Null(t.Report(false, quiet: true));
        Assert.Null(t.Report(false)); // Already known: offline.
        Assert.True(t.Report(true));
    }

    [Theory]
    [InlineData("Unconfirmed 123456.crdownload", "report.pdf", true)] // Chrome, Edge.
    [InlineData("setup.exe.part", "setup.exe", true)] // Firefox.
    [InlineData("photo.jpg.opdownload", "photo.jpg", true)] // Opera.
    [InlineData("notes.txt", "notes2.txt", false)] // The user renaming a file.
    [InlineData("a.crdownload", "b.crdownload", false)] // Still downloading.
    [InlineData("x.part", "desktop.ini", false)]
    [InlineData(".islandx-0f8fad5bd9cb469fa165708677289502.part", "photo.jpg", false)] // From the phone: the island tells that itself.
    public void Download_FinishedOnlyWhenATemporaryNameBecomesTheFile(string oldName, string newName, bool finished) =>
        Assert.Equal(finished, Downloads.Finished(oldName, newName));

    [Fact]
    public void Defaults_NewAlertsOn_ChargedAtFull()
    {
        var s = new IslandSettings();
        Assert.True(s.BrightnessActivity);
        Assert.True(s.NetworkActivity);
        Assert.True(s.DownloadActivity);
        Assert.True(s.ChargedActivity);
        Assert.Equal(100, s.ChargedPercent);
        s.ChargedPercent = 20;
        s.Normalize();
        Assert.Equal(50, s.ChargedPercent);
    }
}
