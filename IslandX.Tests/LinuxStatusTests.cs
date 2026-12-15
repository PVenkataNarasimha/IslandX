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
    public void Mpris_AppIds()
    {
        Assert.Equal("spotify", Mpris.AppId("org.mpris.MediaPlayer2.spotify"));
        Assert.Equal("firefox", Mpris.AppId("org.mpris.MediaPlayer2.firefox.instance_1_42"));
        Assert.True(MediaApps.IsBrowser(Mpris.AppId("org.mpris.MediaPlayer2.chromium.instance1234")));
        Assert.False(MediaApps.IsBrowser(Mpris.AppId("org.mpris.MediaPlayer2.spotify")));
    }
}
