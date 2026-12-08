using IslandX.Core;
using Windows.ApplicationModel;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace IslandX.Services;

/// <summary>What is playing, as the player reports it to Windows.</summary>
public sealed record MediaInfo(
    string Title,
    string Artist,
    string AppName,
    byte[]? Art,
    bool IsPlaying,
    MediaTimeline Timeline,
    bool CanPrevious,
    bool CanNext,
    bool CanPlayPause,
    bool CanSeek,
    bool FromBrowser = false);

/// <summary>
/// Follows Windows' current media session (the one in the volume / quick
/// settings media panel): any player that reports to Windows' media
/// controls, such as Spotify, browsers and Media Player. Event driven: no
/// polling. Create and use it on the UI thread; <see cref="Changed"/> is
/// raised there.
/// </summary>
public sealed class MediaSession : IDisposable
{
    // Album art bigger than this is ignored (players send a few hundred KB at most).
    const ulong MaxArtBytes = 8 * 1024 * 1024;

    SynchronizationContext? _ui;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    GlobalSystemMediaTransportControlsSession? _session;
    string _title = "", _artist = "", _appName = "";
    bool _fromBrowser;
    byte[]? _art;
    int _version;
    bool _disposed;

    /// <summary>The current track, or null when nothing reports media.</summary>
    public MediaInfo? Current { get; private set; }

    /// <summary>True once Windows' media session manager answered.</summary>
    public bool IsConnected => _manager is not null;

    /// <summary>How many apps report media to Windows right now (a separate, one-off request).</summary>
    public static async Task<int> CountSessionsAsync() =>
        (await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).GetSessions().Count;

    public event Action? Changed;

    /// <summary>Problems worth logging (a player failing to answer is normal and not reported).</summary>
    public event Action<string>? Error;

    public async Task StartAsync()
    {
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Start MediaSession on the UI thread.");
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception e) // WinRT failures surface as many exception types.
        {
            Error?.Invoke($"Windows media sessions are unavailable: {e.Message}");
            return;
        }
        if (_disposed)
        {
            return;
        }
        _manager.CurrentSessionChanged += OnCurrentSessionChanged;
        Attach();
    }

    public Task TogglePlayPauseAsync() => Run(s => s.TryTogglePlayPauseAsync());

    public Task NextAsync() => Run(s => s.TrySkipNextAsync());

    public Task PreviousAsync() => Run(s => s.TrySkipPreviousAsync());

    /// <summary>Jumps to a point of the track, 0..1.</summary>
    public Task SeekAsync(double fraction)
    {
        if (Current is not { CanSeek: true } m || !m.Timeline.HasDuration)
        {
            return Task.CompletedTask;
        }
        return Run(s =>
        {
            var t = s.GetTimelineProperties();
            long ticks = t.StartTime.Ticks + (long)(m.Timeline.Duration.Ticks * Math.Clamp(fraction, 0, 1));
            return s.TryChangePlaybackPositionAsync(ticks);
        });
    }

    async Task Run(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        if (_session is not { } s)
        {
            return;
        }
        try
        {
            await command(s);
        }
        catch (Exception)
        {
            // The player closed or refused: nothing to do; its next report updates the island.
        }
    }

    // Events come from a WinRT thread pool: everything runs on the UI thread.

    void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => Post(Attach);

    void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => Post(() => _ = RefreshPropertiesAsync());

    void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => Post(Publish);

    void OnTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => Post(Publish);

    void Post(Action action) => _ui?.Post(_ =>
    {
        if (!_disposed)
        {
            action();
        }
    }, null);

    void Attach()
    {
        Detach();
        try
        {
            _session = _manager?.GetCurrentSession();
        }
        catch (Exception e)
        {
            Error?.Invoke($"Reading the media session failed: {e.Message}");
            _session = null;
        }
        if (_session is { } s)
        {
            s.MediaPropertiesChanged += OnPropertiesChanged;
            s.PlaybackInfoChanged += OnPlaybackChanged;
            s.TimelinePropertiesChanged += OnTimelineChanged;
            _appName = AppName(s);
            _fromBrowser = MediaApps.IsBrowser(s.SourceAppUserModelId);
        }
        _ = RefreshPropertiesAsync();
    }

    void Detach()
    {
        if (_session is { } s)
        {
            s.MediaPropertiesChanged -= OnPropertiesChanged;
            s.PlaybackInfoChanged -= OnPlaybackChanged;
            s.TimelinePropertiesChanged -= OnTimelineChanged;
            _session = null;
        }
    }

    async Task RefreshPropertiesAsync()
    {
        int version = ++_version; // A newer refresh wins over a slower older one.
        var session = _session;
        string title = "", artist = "";
        byte[]? art = null;
        if (session is not null)
        {
            try
            {
                var p = await session.TryGetMediaPropertiesAsync();
                if (version != _version)
                {
                    return;
                }
                title = p?.Title?.Trim() ?? "";
                artist = (string.IsNullOrWhiteSpace(p?.Artist) ? p?.AlbumArtist : p.Artist)?.Trim() ?? "";
                bool sameTrack = title == _title && artist == _artist && _art is not null;
                art = sameTrack ? _art : p?.Thumbnail is { } thumb ? await ReadArtAsync(thumb) : null;
            }
            catch (Exception)
            {
                // The player closed while answering: treat as nothing playing.
                title = artist = "";
                art = null;
            }
        }
        if (version != _version || _disposed)
        {
            return;
        }
        (_title, _artist, _art) = (title, artist, art);
        Publish();
    }

    static async Task<byte[]?> ReadArtAsync(IRandomAccessStreamReference reference)
    {
        using var stream = await reference.OpenReadAsync();
        if (stream.Size is 0 or > MaxArtBytes)
        {
            return null;
        }
        using var reader = new DataReader(stream);
        uint size = (uint)stream.Size;
        await reader.LoadAsync(size);
        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        return bytes;
    }

    void Publish()
    {
        MediaInfo? info = null;
        if (_session is { } s && (_title.Length > 0 || _artist.Length > 0))
        {
            try
            {
                var playback = s.GetPlaybackInfo();
                var t = s.GetTimelineProperties();
                var c = playback.Controls;
                bool playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var timeline = new MediaTimeline(t.Position - t.StartTime, t.EndTime - t.StartTime, t.LastUpdatedTime, playing, playback.PlaybackRate ?? 1);
                info = new MediaInfo(_title, _artist, _appName, _art, playing, timeline,
                    c.IsPreviousEnabled, c.IsNextEnabled, c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled,
                    c.IsPlaybackPositionEnabled && timeline.HasDuration, _fromBrowser);
            }
            catch (Exception)
            {
                info = null; // The session closed under us; the manager reports the next one.
            }
        }
        Current = info;
        Changed?.Invoke();
    }

    static string AppName(GlobalSystemMediaTransportControlsSession s)
    {
        string id = s.SourceAppUserModelId ?? "";
        try
        {
            // Store apps can be named by Windows; desktop apps throw here.
            string name = AppInfo.GetFromAppUserModelId(id).DisplayInfo.DisplayName;
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }
        catch (Exception)
        {
        }
        return MediaApps.FriendlyName(id);
    }

    public void Dispose()
    {
        _disposed = true;
        Detach();
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager = null;
        }
    }
}
