using IslandX.Core;

namespace IslandX.Tests;

public class MacStatusTests
{
    [Fact]
    public void Finds_the_wifi_adapter()
    {
        const string Ports = "\nHardware Port: Ethernet\nDevice: en5\nEthernet Address: aa\n\nHardware Port: Wi-Fi\nDevice: en0\nEthernet Address: bb\n";
        Assert.Equal("en0", MacStatus.WifiDevice(Ports));
        Assert.Null(MacStatus.WifiDevice("Hardware Port: Ethernet\nDevice: en0\n"));
        Assert.Null(MacStatus.WifiDevice("Hardware Port: Wi-Fi"));
    }

    [Theory]
    [InlineData("Current Wi-Fi Network: Home 5G\n", "Home 5G")]
    [InlineData("You are not associated with an AirPort network.\n", "")]
    [InlineData("", "")]
    public void Reads_the_wifi_name(string answer, string name) => Assert.Equal(name, MacStatus.WifiName(answer));

    [Fact]
    public void Reads_bluetooth_devices_connected_first()
    {
        const string Json = """
            {"SPBluetoothDataType":[{"controller_properties":{"controller_state":"attrib_on"},
            "device_connected":[{"AirPods Pro":{"device_address":"AA:BB","device_batteryLevelCase":"20%","device_batteryLevelLeft":"80%","device_batteryLevelRight":"74%"}}],
            "device_not_connected":[{"Mouse":{"device_address":"CC:DD"}},{"Keyboard":{"device_address":"EE:FF"}}]}]}
            """;
        var b = MacStatus.Bluetooth(Json)!;
        Assert.True(b.On);
        Assert.Equal([new("AA:BB", "AirPods Pro", true, 74), new("EE:FF", "Keyboard", false, null), new("CC:DD", "Mouse", false, null)], b.Devices);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"SPBluetoothDataType\":[]}")]
    [InlineData("{\"SPBluetoothDataType\":[{}]}")]
    public void No_bluetooth_is_null(string json) => Assert.Null(MacStatus.Bluetooth(json));

    [Fact]
    public void Reads_a_playing_song_with_either_decimal_mark()
    {
        var spotify = MacStatus.Playing("playing\nSong\nArtist\n215000\n12,5\nspotify:track:1\nhttps://i.scdn.co/image/x\n", milliseconds: true)!;
        Assert.True(spotify.IsPlaying);
        Assert.Equal((TimeSpan.FromSeconds(215), TimeSpan.FromSeconds(12.5)), (spotify.Length, spotify.Position));
        Assert.Equal("https://i.scdn.co/image/x", spotify.Picture);
        var music = MacStatus.Playing("paused\nSong\n\n215.25\n0.0\n9F\n\n", milliseconds: false);
        Assert.Null(MacStatus.Playing("\n", milliseconds: false));
        Assert.Equal(TimeSpan.FromSeconds(215.25), music!.Length);
        Assert.False(music.IsPlaying);
    }

    [Theory]
    [InlineData("com.google.Chrome.helper", "com.google.Chrome")]
    [InlineData("com.google.Chrome.helper.renderer", "com.google.Chrome")]
    [InlineData("us.zoom.xos", "us.zoom.xos")]
    [InlineData("com.apple.WebKit.GPU", "com.apple.Safari")]
    [InlineData("com.apple.FaceTime", "com.apple.FaceTime")]
    [InlineData("com.apple.CoreSpeech", null)]
    [InlineData("", null)]
    public void Names_the_app_that_records(string bundle, string? app) => Assert.Equal(app, MacStatus.OwnerApp(bundle));

    [Fact]
    public void Login_opens_the_app_or_runs_the_program()
    {
        string app = MacStatus.LaunchAgent("x", "/Applications/A & B.app/Contents/MacOS/islandx");
        Assert.Contains("<string>/usr/bin/open</string>", app);
        Assert.Contains("<string>/Applications/A &amp; B.app</string>", app);
        Assert.Contains("<string>/Users/me/islandx</string>", MacStatus.LaunchAgent("x", "/Users/me/islandx"));
        System.Xml.Linq.XDocument.Parse(app);
    }

    [Fact]
    public void Every_shortcut_key_up_to_F12_has_its_own_code()
    {
        int[] keys = [0x20, .. Enumerable.Range('A', 26), .. Enumerable.Range('0', 10), .. Enumerable.Range(0x70, 12)];
        Assert.Equal(keys.Length, keys.Select(k => MacStatus.KeyCode(k)).Where(c => c is not null).Distinct().Count());
        Assert.Null(MacStatus.KeyCode(0x7C));
    }
}
