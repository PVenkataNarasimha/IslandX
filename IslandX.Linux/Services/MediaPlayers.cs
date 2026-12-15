using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using IslandX.Core;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>What a music player is playing.</summary>
sealed record Track(string Player, string AppName, string Title, string Artist, string ArtUrl, string TrackId, MediaTimeline Timeline,
    bool IsPlaying, bool CanPrevious, bool CanNext, bool CanPlayPause, bool CanSeek, bool FromBrowser);

/// <summary>
/// Follows the music players on the session bus (MPRIS: Spotify, browsers, VLC, Rhythmbox and most others).
/// Event driven, no polling. Use it on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
sealed class MediaPlayers : IDisposable
{
    const string ObjectPath = "/org/mpris/MediaPlayer2", PlayerInterface = "org.mpris.MediaPlayer2.Player", Properties = "org.freedesktop.DBus.Properties";
    const int MaxArtBytes = 8 * 1024 * 1024;
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(3); // A player that hangs is skipped.

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxArtBytes };
    readonly Dictionary<string, string> _names = [];
    DBusConnection? _bus;
    bool _reading, _again;
    string _artUrl = "";

    public Track? Current { get; private set; }

    /// <summary>The current track's picture; arrives a moment after the track.</summary>
    public Bitmap? Art { get; private set; }

    /// <summary>The picture's main colour (<see cref="ArtColor"/>), or null.</summary>
    public string? ArtHex { get; private set; }

    /// <summary>Browser tabs count as players too.</summary>
    public bool FromBrowsers { get; set; } = true;

    public event Action? Changed;

    public async Task StartAsync()
    {
        try
        {
            _bus = new DBusConnection(DBusAddress.Session ?? throw new InvalidOperationException("no session bus"));
            await _bus.ConnectAsync();
            var ui = SynchronizationContext.Current;
            // Players that start or stop. Filtered here: the library writes MatchRule.Arg0Namespace wrongly (0.94.1).
            await _bus.AddMatchAsync(
                new MatchRule { Type = MessageType.Signal, Sender = "org.freedesktop.DBus", Interface = "org.freedesktop.DBus", Member = "NameOwnerChanged" },
                static (Message m, object? _) => m.GetBodyReader().ReadString(),
                (Notification<string> n) =>
                {
                    if (!n.IsCompletion && n.Value.StartsWith(Mpris.Prefix, StringComparison.Ordinal))
                    {
                        Refresh();
                    }
                }, ui!, ObserverFlags.None, null);
            foreach (var (from, signal) in new[] { (Properties, "PropertiesChanged"), (PlayerInterface, "Seeked") })
            {
                await _bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Interface = from, Member = signal, Path = ObjectPath }, (Notification n) =>
                {
                    if (!n.IsCompletion)
                    {
                        Refresh();
                    }
                }, ui!, ObserverFlags.None, null);
            }
            Refresh();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: no music ({e.Message})."); // Everything else still works.
        }
    }

    public void PlayPause() => Command("PlayPause");
    public void Next() => Command("Next");
    public void Previous() => Command("Previous");

    public void Seek(double fraction)
    {
        if (Current is { CanSeek: true } t && t.TrackId.Length > 0)
        {
            long at = (long)(t.Timeline.Duration.TotalMicroseconds * Math.Clamp(fraction, 0, 1));
            Send(t.Player, "SetPosition", (t.TrackId, at));
        }
    }

    void Command(string member)
    {
        if (Current is { } t)
        {
            Send(t.Player, member);
        }
    }

    async void Send(string player, string member, (string TrackId, long Position)? seek = null)
    {
        try
        {
            await _bus!.CallMethodAsync(Message()).WaitAsync(Patience);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: {member} failed ({e.Message}).");
        }

        MessageBuffer Message()
        {
            var w = _bus!.GetMessageWriter();
            w.WriteMethodCallHeader(player, ObjectPath, PlayerInterface, member, seek is null ? null : "ox");
            if (seek is { } to)
            {
                w.WriteObjectPath(to.TrackId);
                w.WriteInt64(to.Position);
            }
            return w.CreateMessage();
        }
    }

    public async void Refresh()
    {
        if (_bus is null)
        {
            return;
        }
        if (_reading)
        {
            _again = true; // Signals come in bursts: read once more after this time.
            return;
        }
        _reading = true;
        try
        {
            do
            {
                _again = false;
                await ReadAsync();
            } while (_again);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: reading the music player failed ({e.Message}).");
        }
        finally
        {
            _reading = false;
        }
    }

    async Task ReadAsync()
    {
        var tracks = new List<Track>();
        foreach (string player in (await _bus!.ListServicesAsync()).Where(n => n.StartsWith(Mpris.Prefix, StringComparison.Ordinal)))
        {
            try
            {
                if (await ReadPlayerAsync(player) is { } t && (FromBrowsers || !t.FromBrowser))
                {
                    tracks.Add(t);
                }
            }
            catch (Exception e) when (e is DBusExceptionBase or TimeoutException or InvalidOperationException)
            {
                // Closing right now, or it answers oddly: leave it out.
            }
        }
        // One that plays first; among paused ones, the one already shown.
        Current = tracks.OrderByDescending(t => t.IsPlaying).ThenByDescending(t => t.Player == Current?.Player).FirstOrDefault();
        Changed?.Invoke();
        await LoadArtAsync(Current?.ArtUrl ?? "");
    }

    async Task<Track?> ReadPlayerAsync(string player)
    {
        var p = await GetAllAsync(player, PlayerInterface);
        string status = Text(p, "PlaybackStatus");
        var meta = p.TryGetValue("Metadata", out var m) && m.Type == VariantValueType.Dictionary ? m.GetDictionary<string, VariantValue>() : [];
        string title = Text(meta, "xesam:title").Trim();
        string artist = meta.TryGetValue("xesam:artist", out var a) && a.Type == VariantValueType.Array ? string.Join(", ", a.GetArray<string>()).Trim() : "";
        if (status == "Stopped" || (title.Length == 0 && artist.Length == 0))
        {
            return null;
        }
        string id = Mpris.AppId(player);
        if (!_names.TryGetValue(player, out string? name))
        {
            name = Text(await GetAllAsync(player, "org.mpris.MediaPlayer2"), "Identity");
            _names[player] = name = name.Length > 0 ? name : MediaApps.FriendlyName(id);
        }
        bool playing = status == "Playing";
        var timeline = new MediaTimeline(Micros(p, "Position"), Micros(meta, "mpris:length"), DateTimeOffset.Now, playing, Number(p, "Rate") ?? 1);
        return new Track(player, name, title, artist, Text(meta, "mpris:artUrl"), Text(meta, "mpris:trackid"), timeline, playing,
            Flag(p, "CanGoPrevious"), Flag(p, "CanGoNext"), Flag(p, "CanPause") || Flag(p, "CanPlay"), Flag(p, "CanSeek"), MediaApps.IsBrowser(id));
    }

    Task<Dictionary<string, VariantValue>> GetAllAsync(string player, string from)
    {
        return _bus!.CallMethodAsync(Message(), static (Message m, object? _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null).WaitAsync(Patience);

        MessageBuffer Message()
        {
            var w = _bus!.GetMessageWriter();
            w.WriteMethodCallHeader(player, ObjectPath, Properties, "GetAll", "s");
            w.WriteString(from);
            return w.CreateMessage();
        }
    }

    static string Text(Dictionary<string, VariantValue> d, string key) => !d.TryGetValue(key, out var v) ? "" : v.Type switch
    {
        VariantValueType.String => v.GetString(),
        VariantValueType.ObjectPath => v.GetObjectPathAsString(),
        _ => "",
    };

    static bool Flag(Dictionary<string, VariantValue> d, string key) => d.TryGetValue(key, out var v) && v.Type == VariantValueType.Bool && v.GetBool();

    /// <summary>Players disagree on the number type (int64 by the standard; uint64 and double are seen).</summary>
    static double? Number(Dictionary<string, VariantValue> d, string key) => !d.TryGetValue(key, out var v) ? null : v.Type switch
    {
        VariantValueType.Int64 => v.GetInt64(),
        VariantValueType.UInt64 => v.GetUInt64(),
        VariantValueType.Int32 => v.GetInt32(),
        VariantValueType.UInt32 => v.GetUInt32(),
        VariantValueType.Double => v.GetDouble(),
        _ => null,
    };

    static TimeSpan Micros(Dictionary<string, VariantValue> d, string key) =>
        Number(d, key) is { } n and > 0 and < 1e13 ? TimeSpan.FromMicroseconds(n) : TimeSpan.Zero;

    // Pictures: a file the player wrote, or an https address (Spotify's are on its own servers).

    async Task LoadArtAsync(string url)
    {
        if (url == _artUrl)
        {
            return;
        }
        _artUrl = url;
        Bitmap? art = null;
        string? hex = null;
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && await BytesAsync(uri) is { } bytes)
            {
                (art, hex) = await Task.Run(() => Decode(bytes));
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: no album picture ({e.Message}).");
        }
        // The old one isn't disposed here: a frame being drawn may still use it.
        (Art, ArtHex) = (art, hex);
        Changed?.Invoke();
    }

    async Task<byte[]?> BytesAsync(Uri uri)
    {
        if (uri.IsFile)
        {
            var file = new FileInfo(uri.LocalPath);
            return file.Exists && file.Length <= MaxArtBytes ? await File.ReadAllBytesAsync(file.FullName) : null;
        }
        return uri.Scheme == Uri.UriSchemeHttps ? await _http.GetByteArrayAsync(uri) : null;
    }

    static (Bitmap, string?) Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var art = Bitmap.DecodeToWidth(stream, 240);
        using var small = art.CreateScaledBitmap(new PixelSize(32, 32));
        var pixels = new byte[32 * 32 * 4];
        unsafe
        {
            fixed (byte* p = pixels)
            {
                small.CopyPixels(new PixelRect(0, 0, 32, 32), (nint)p, pixels.Length, 32 * 4);
            }
        }
        if (small.Format == PixelFormats.Rgba8888)
        {
            for (int i = 0; i < pixels.Length; i += 4)
            {
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            }
        }
        return (art, ArtColor.Pick(pixels));
    }

    public void Dispose()
    {
        _bus?.Dispose();
        _http.Dispose();
    }
}
