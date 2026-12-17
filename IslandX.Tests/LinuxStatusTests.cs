using IslandX.Core;

namespace IslandX.Tests;

public sealed class LinuxStatusTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("islandx-power-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    void Supply(string name, params (string File, string Value)[] files)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_folder, name)).FullName;
        foreach (var (file, value) in files)
        {
            File.WriteAllText(Path.Combine(dir, file), value + "\n");
        }
    }

    [Fact]
    public void Battery_Discharging_WithTimeLeft()
    {
        Supply("AC", ("type", "Mains"), ("online", "0"));
        Supply("BAT0", ("type", "Battery"), ("capacity", "62"), ("status", "Discharging"), ("energy_now", "30000000"), ("energy_full", "48000000"), ("power_now", "15000000"));
        Assert.Equal(new BatteryState(true, false, false, false, 62, 7200), LinuxBattery.Read(_folder));
    }

    [Fact]
    public void Battery_Charging_AndTwoBatteriesByCapacity()
    {
        Supply("ADP1", ("type", "Mains"), ("online", "1"));
        Supply("BAT0", ("type", "Battery"), ("capacity", "100"), ("status", "Full"), ("energy_now", "20"), ("energy_full", "20"));
        Supply("BAT1", ("type", "Battery"), ("capacity", "0"), ("status", "Charging"), ("energy_now", "0"), ("energy_full", "60"));
        var s = LinuxBattery.Read(_folder);
        Assert.True(s.Charging && s.AcOnline);
        Assert.Equal(25, s.Percent);
        Assert.Equal(-1, s.SecondsLeft);
    }

    [Fact]
    public void Desktop_AndAMouseBattery_AreNoBattery()
    {
        Assert.Equal(BatteryState.None, LinuxBattery.Read(Path.Combine(_folder, "missing")));
        Supply("hidpp_battery_0", ("type", "Battery"), ("scope", "Device"), ("capacity", "40"), ("status", "Discharging"));
        Assert.Equal(BatteryState.None, LinuxBattery.Read(_folder));
    }

    [Fact]
    public void Pactl_VolumeMuteAndEvents()
    {
        Assert.Equal(70, Pactl.Volume("Volume: front-left: 45875 /  70% / -9.29 dB,   front-right: 32768 /  50% / -18.06 dB\n        balance -0.29"));
        Assert.Equal(125, Pactl.Volume("Volume: mono: 81920 / 125% / 5.81 dB"));
        Assert.Null(Pactl.Volume("Failed to get sink information: No such entity"));
        Assert.True(Pactl.Muted("Mute: yes"));
        Assert.False(Pactl.Muted("Mute: no"));
        Assert.True(Pactl.IsSpeakerEvent("Event 'change' on sink #57"));
        Assert.True(Pactl.IsSpeakerEvent("Event 'change' on server #4294967295"));
        Assert.False(Pactl.IsSpeakerEvent("Event 'change' on sink-input #91"));
        Assert.False(Pactl.IsSpeakerEvent("Event 'new' on client #91"));
        Assert.False(Pactl.IsSpeakerEvent(null));
    }

    [Fact]
    public void Stats_Processor()
    {
        var a = LinuxStats.Cpu("cpu  100 20 30 800 50 0 0 0 0 0\ncpu0 100 20 30 800 50 0 0 0 0 0\n")!.Value;
        var b = LinuxStats.Cpu("cpu  130 20 40 850 60 0 0 0 0 0\n")!.Value;
        Assert.Equal((850, 880, 120), a); // Waiting for the disk counts as idle, and the kernel's time includes idle.
        Assert.Equal(40, SystemStats.CpuPercent(a.Idle, a.Kernel, a.User, b.Idle, b.Kernel, b.User)!.Value, 6);
        Assert.Null(LinuxStats.Cpu(""));
    }

    [Fact]
    public void Stats_Memory()
    {
        Assert.Equal((6.0 * 1024 * 1024, 8.0 * 1024 * 1024), LinuxStats.Memory("MemTotal:        8192 kB\nMemFree:          100 kB\nMemAvailable:    2048 kB\n"));
        Assert.Null(LinuxStats.Memory(""));
    }

    [Fact]
    public void Stats_NetworkAndDisks_CountOnlyWhatIsAsked()
    {
        const string Net = "Inter-|   Receive                                                |  Transmit\n face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets\n"
            + "    lo:  500       5    0    0    0     0          0         0      500       5    0    0    0     0       0          0\n"
            + "wlp2s0:12000      90    0    0    0     0          0         0     3400      40    0    0    0     0       0          0\n";
        Assert.Equal((12000, 3400), LinuxStats.Network(Net, n => n != "lo"));
        Assert.Equal((0, 0), LinuxStats.Network("", _ => true));

        const string Disks = "   7       0 loop0 10 0 10 1 0 0 0 0 0 9 1\n 259       0 nvme0n1 900 10 5000 300 800 20 6000 400 0 1234 700 0 0 0 0\n 259       1 nvme0n1p1 9 0 9 1 0 0 0 0 0 5 1\n";
        Assert.Equal(new Dictionary<string, long> { ["nvme0n1"] = 1234 }, LinuxStats.Disks(Disks, d => d == "nvme0n1"));
    }

    [Theory]
    [InlineData(true, null, "en_IN.UTF-8", "en_US.UTF-8")] // Ubuntu in English with Indian formats.
    [InlineData(false, null, null, "en_US.UTF-8")]
    [InlineData(false, "en_US.UTF-8", "en_IN.UTF-8", "en_IN.UTF-8")]
    [InlineData(true, null, "", "C.UTF-8")]
    [InlineData(true, null, null, null)]
    [InlineData(true, null, null, "de_DE@euro")]
    [InlineData(true, null, null, "en_??")]
    public void Region_Measurements(bool metric, string? all, string? measurement, string? lang) =>
        Assert.Equal(metric, LinuxRegion.IsMetric(name => name switch { "LC_ALL" => all, "LC_MEASUREMENT" => measurement, "LANG" => lang, _ => null }));

    [Fact]
    public void Mpris_AppIds()
    {
        Assert.Equal("spotify", Mpris.AppId("org.mpris.MediaPlayer2.spotify"));
        Assert.Equal("firefox", Mpris.AppId("org.mpris.MediaPlayer2.firefox.instance_1_42"));
        Assert.True(MediaApps.IsBrowser(Mpris.AppId("org.mpris.MediaPlayer2.chromium.instance1234")));
        Assert.False(MediaApps.IsBrowser(Mpris.AppId("org.mpris.MediaPlayer2.spotify")));
    }

    [Fact]
    public void Nmcli_Fields_KeepColonsInNames()
    {
        Assert.Equal(["*", "82", "WPA2", "Cafe: upstairs"], Nmcli.Fields("*:82:WPA2:Cafe\\: upstairs"));
        Assert.Equal(["a\\b", ""], Nmcli.Fields("a\\\\b:"));
    }

    [Fact]
    public void Nmcli_Networks_EachNameOnce_ConnectedFirst()
    {
        var saved = Nmcli.Saved("connection.uuid:id-1\n802-11-wireless.ssid:Home\n\nconnection.uuid:id-2\n802-11-wireless.ssid:Cafe\\: upstairs\n");
        var list = Nmcli.Networks(" :95:WPA2:Neighbour\n :40:WPA2:Home\n*:71:WPA2:Home\n :88:WPA2:\n :60::Free\n :50:WPA2:Cafe\\: upstairs\n", saved);
        Assert.Equal(
        [
            new("Home", 71, Secured: true, Connected: true, "id-1"),
            new("Neighbour", 95, Secured: true, Connected: false, null),
            new("Free", 60, Secured: false, Connected: false, null),
            new("Cafe: upstairs", 50, Secured: true, Connected: false, "id-2"),
        ], list);
        Assert.Equal([true, false, true, true], list.Select(n => n.IsReady));
        Assert.Empty(Nmcli.Networks("", saved));
    }

    [Fact]
    public void Backlight_TheFinestDriver_NeverOff()
    {
        Assert.Null(LinuxBacklight.Read(_folder));
        Assert.Null(LinuxBacklight.Read(Path.Combine(_folder, "missing")));
        Supply("acpi_video0", ("brightness", "3"), ("max_brightness", "7"));
        Supply("intel_backlight", ("brightness", "600"), ("max_brightness", "1200"));
        var screen = LinuxBacklight.Read(_folder)!;
        Assert.Equal(("intel_backlight", 50), (screen.Name, screen.Percent));
        Assert.Equal((300, 1200, 1), (screen.LevelFor(25), screen.LevelFor(100), screen.LevelFor(0)));
    }

    [Fact]
    public async Task Watchers_ReportFinishedFiles()
    {
        using var downloads = new DownloadWatcher(_folder);
        using var screenshots = new ScreenshotWatcher(_folder);
        var download = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var screenshot = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        downloads.Finished += download.SetResult;
        screenshots.Saved += screenshot.SetResult;

        string partial = Path.Combine(_folder, "report.pdf.crdownload"), done = Path.Combine(_folder, "report.pdf"), shot = Path.Combine(_folder, "shot.png");
        File.WriteAllText(partial, "x");
        File.Move(partial, done);
        File.WriteAllText(shot, "x");

        Assert.Equal(done, await download.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(shot, await screenshot.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }
}
