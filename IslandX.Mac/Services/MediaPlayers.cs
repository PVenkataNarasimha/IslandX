using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// Follows Spotify and Apple's Music. Both announce every change to the whole Mac, so nothing polls; what they
/// play is then asked with AppleScript, for which macOS asks the user once for each player. Never starts one.
/// Use it on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
sealed class MediaPlayers : IDisposable
{
    sealed record Player(string Id, string Name, string Announces);

    static readonly Player[] Known =
    [
        new("com.spotify.client", "Spotify", "com.spotify.client.PlaybackStateChanged"),
        new("com.apple.Music", "Music", "com.apple.Music.playerInfo"),
    ];

    /// <summary>One line each: state, title, artist, length, position, id, picture. Music has no address for its picture.</summary>
    const string Question = """
        tell application id "{0}"
            if player state is stopped then return ""
            set t to current track
            set n to linefeed
            return (player state as text) & n & (name of t) & n & (artist of t) & n & (duration of t) & n & (player position) & n & ({1} of t) & n & ({2})
        end tell
        """;

    const string SavePicture = """
        on run a
            tell application id "com.apple.Music" to set d to raw data of artwork 1 of current track
            set f to open for access (POSIX file (item 1 of a)) with write permission
            set eof f to 0
            write d to f
            close access f
        end run
        """;

    static readonly string Pictures = Path.Combine(Path.GetTempPath(), "IslandX");

    readonly AlbumArt _art = new();
    readonly HashSet<string> _refused = [];
    bool _reading, _again;

    public Track? Current { get; private set; }

    /// <summary>The current track's picture; arrives a moment after the track.</summary>
    public Bitmap? Art => _art.Picture;

    /// <summary>The picture's main colour (<see cref="ArtColor"/>), or null.</summary>
    public string? ArtHex => _art.Hex;

    /// <summary>Web browsers don't tell on a Mac: nothing changes with it.</summary>
    public bool FromBrowsers { get; set; }

    public event Action? Changed;

    public Task StartAsync()
    {
        foreach (var player in Known)
        {
            CF.Listen(player.Announces, Refresh);
        }
        Refresh();
        return Task.CompletedTask;
    }

    public void PlayPause() => Tell("playpause");
    public void Next() => Tell("next track");
    public void Previous() => Tell("previous track");

    public void Seek(double fraction)
    {
        if (Current is { CanSeek: true } t)
        {
            Tell(FormattableString.Invariant($"set player position to {t.Timeline.Duration.TotalSeconds * Math.Clamp(fraction, 0, 1):0.0}"));
        }
    }

    async void Tell(string what)
    {
        if (Current is { } t)
        {
            var result = await AppleScript.RunAsync($"tell application id \"{t.Player}\" to {what}");
            if (result.Error is { } error)
            {
                Console.Error.WriteLine($"IslandX: {t.AppName} didn't do that ({error}).");
            }
            Refresh();
        }
    }

    public async void Refresh()
    {
        if (_reading)
        {
            _again = true; // Announcements come in bursts: read once more after this time.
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
        foreach (var player in Known.Where(p => InstalledApps.IsRunning(p.Id)))
        {
            bool spotify = player.Name == "Spotify";
            string question = Question.Replace("{0}", player.Id).Replace("{1}", spotify ? "id" : "persistent ID").Replace("{2}", spotify ? "artwork url of t" : "\"\"");
            var answer = await AppleScript.RunAsync(question);
            if (answer.Error is { } error)
            {
                if (_refused.Add(player.Id))
                {
                    Console.Error.WriteLine($"IslandX: {player.Name} doesn't say what it plays ({error}). Allow it in System Settings > Privacy & Security > Automation.");
                }
            }
            else if (MacStatus.Playing(answer.Output, milliseconds: spotify) is { } t)
            {
                var timeline = new MediaTimeline(t.Position, t.Length, DateTimeOffset.Now, t.IsPlaying, 1);
                tracks.Add(new Track(player.Id, player.Name, t.Title, t.Artist, t.Picture, t.Id, timeline, t.IsPlaying, CanPrevious: true, CanNext: true, CanPlayPause: true, CanSeek: t.Length > TimeSpan.Zero, FromBrowser: false));
            }
        }
        // One that plays first; among paused ones, the one already shown.
        Current = tracks.OrderByDescending(t => t.IsPlaying).ThenByDescending(t => t.Player == Current?.Player).FirstOrDefault();
        Changed?.Invoke();
        if (await _art.LoadAsync(Current is { Player: "com.apple.Music" } music ? await SavedPictureAsync(music) : Current?.ArtUrl ?? ""))
        {
            Changed?.Invoke();
        }
    }

    string _saved = "", _savedFor = "";

    /// <summary>Music gives its picture only as data: kept in one temporary file.</summary>
    async Task<string> SavedPictureAsync(Track t)
    {
        if (t.TrackId == _savedFor)
        {
            return _saved;
        }
        _savedFor = t.TrackId;
        if (_saved.Length > 0)
        {
            File.Delete(new Uri(_saved).LocalPath);
        }
        Directory.CreateDirectory(Pictures);
        string file = Path.Combine(Pictures, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t.TrackId)))[..16]);
        bool worked = (await AppleScript.RunAsync(SavePicture, file)).Error is null && File.Exists(file);
        return _saved = worked ? new Uri(file).AbsoluteUri : ""; // Not every song has one.
    }

    public void Dispose()
    {
        _art.Dispose();
        if (_saved.Length > 0)
        {
            File.Delete(new Uri(_saved).LocalPath);
        }
    }
}

/// <summary>Runs AppleScript, macOS's way for one app to ask another something.</summary>
static class AppleScript
{
    /// <summary>What the user typed or another app said goes in <paramref name="args"/>, never in the script itself.</summary>
    public static Task<Command.Result> RunAsync(string script, params string[] args) => Command.RunAsync("/usr/bin/osascript", ["-e", script, "--", .. args]);
}
