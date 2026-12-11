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
}
