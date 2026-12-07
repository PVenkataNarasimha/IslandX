namespace IslandX.App;

/// <summary>Live state the Diagnostics and Overview pages read.</summary>
public partial class IslandWindow
{
    public bool NotificationsListening => _notifications is not null;
    public bool ClipboardListening => _clipListening;
    public bool MediaConnected => _media.IsConnected;

    /// <summary>"Title · App" while something reports media, else null.</summary>
    public string? NowPlayingText => _music is null ? null : $"{_music.Title} · {_music.AppName}";
}
