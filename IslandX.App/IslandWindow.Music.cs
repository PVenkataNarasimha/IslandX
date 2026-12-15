using IslandX.Core;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// The music part of the island: follows Windows' current media session.
/// Timers run only while their result is visible: the level bars while
/// music plays and the island is shown, the progress clock while the
/// island is open and music plays.
/// </summary>
public partial class IslandWindow
{
    static readonly double[] BarShape = [0.55, 1.0, 0.8, 0.45];

    readonly MediaSession _media = new();
    readonly AudioPeakMeter _meter = new();
    readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _barsTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly DispatcherTimer _peekTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly DispatcherTimer _musicGoneTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly double[] _levels = new double[4];

    MediaInfo? _music;
    byte[]? _artBytes;
    ImageSource? _art;
    string? _artColor;
    string? _trackKey;
    bool _mediaStarted;

    /// <summary>Messages for the log file.</summary>
    public event Action<string>? LogMessage;

    bool MusicShown => _s.MusicEnabled && _music is not null;

    void InitMusic()
    {
        _progressTimer.Tick += (_, _) => UpdateProgress();
        _barsTimer.Tick += (_, _) => UpdateBars();
        _peekTimer.Tick += (_, _) =>
        {
            _peekTimer.Stop();
            if (_isExpanded && !_pinned && !_hover)
            {
                Collapse(restoreFocus: false);
            }
        };
        _musicGoneTimer.Tick += (_, _) =>
        {
            _musicGoneTimer.Stop();
            ShowMusic(null);
        };
        _media.Changed += OnMediaChanged;
        _media.Error += m => LogMessage?.Invoke(m);
        View.PlayButton.Click += (_, _) => MediaCommand(_media.TogglePlayPauseAsync);
        View.PreviousButton.Click += (_, _) => MediaCommand(_media.PreviousAsync);
        View.NextButton.Click += (_, _) => MediaCommand(_media.NextAsync);
        View.SeekRequested += f => MediaCommand(() => _media.SeekAsync(f));
    }

    async void StartMusic()
    {
        if (_mediaStarted)
        {
            return;
        }
        _mediaStarted = true;
        await _media.StartAsync();
    }

    void MediaCommand(Func<Task> command)
    {
        if (!_pinned)
        {
            Expand(pinned: true); // Using a control opens a hover preview for good.
        }
        _ = command();
    }

    void OnMediaChanged()
    {
        if (_media.Current is { } m && (_s.MusicFromBrowsers || !m.FromBrowser))
        {
            _musicGoneTimer.Stop();
            ShowMusic(m);
        }
        else if (_music is not null && !_musicGoneTimer.IsEnabled)
        {
            // Players often drop the session for a moment between tracks: don't shrink and regrow.
            _musicGoneTimer.Start();
        }
    }

    void ShowMusic(MediaInfo? m)
    {
        bool wasShown = MusicShown;
        string? key = m is null ? null : m.Title + "\n" + m.Artist;
        bool newTrack = key is not null && key != _trackKey;
        _trackKey = key;
        _music = m;
        if (!ReferenceEquals(m?.Art, _artBytes))
        {
            _artBytes = m?.Art;
            _art = DecodeArt(_artBytes);
            _artColor = ColorOf(_art as BitmapSource);
        }
        RefreshMusic();
        if (MusicShown != wasShown)
        {
            UpdateTargets(); // The compact island widens or narrows.
            Animate();
        }
        if (newTrack && m!.IsPlaying)
        {
            Peek();
        }
    }

    /// <summary>Re-applies the music state (after settings, visibility or expansion changes).</summary>
    void RefreshMusic()
    {
        RefreshDashboardMusic();
        UpdateCompactFocus();
        View.SetArtColor(MusicShown && _s.MusicArtColors ? _artColor : null);
        View.SetMusic(MusicShown ? _music : null, _art);
        bool playing = MusicShown && _music!.IsPlaying && IsVisible;

        bool still = ReducedMotion || _s.Motion == MotionPreference.Off;
        if (playing && _s.MusicWaveform && !still)
        {
            _barsTimer.Start();
        }
        else
        {
            _barsTimer.Stop();
            // Reduced motion: still bars that say "playing", and no timer at all.
            for (int i = 0; i < _levels.Length; i++)
            {
                _levels[i] = playing && _s.MusicWaveform ? 0.45 * BarShape[i] : 0;
            }
            View.SetLevels(_levels, expanded: false);
            View.SetLevels(_levels, expanded: true);
        }

        if (MusicShown && _isExpanded)
        {
            UpdateProgress();
        }
        if (playing && _isExpanded)
        {
            _progressTimer.Start();
        }
        else
        {
            _progressTimer.Stop();
        }
    }

    void UpdateProgress()
    {
        if (_music is { } m)
        {
            View.SetProgress(m.Timeline.At(DateTimeOffset.Now), m.Timeline.Duration);
        }
    }

    void UpdateBars()
    {
        // Square root: quiet music still moves the bars visibly.
        double level = Math.Sqrt(_meter.Read());
        double t = Environment.TickCount64 / 1000.0;
        for (int i = 0; i < _levels.Length; i++)
        {
            // Each bar wobbles at its own pace, so equal levels don't look like one block.
            double target = level * BarShape[i] * (0.7 + 0.3 * Math.Sin(t * (5.3 + 1.7 * i) + i));
            _levels[i] = target > _levels[i] ? target : _levels[i] * 0.75 + target * 0.25;
        }
        View.SetLevels(_levels, _isExpanded);
    }

    /// <summary>Opens the island briefly for a new track, unless the user is busy with it.</summary>
    void Peek()
    {
        if (!_s.MusicShowOnTrackChange || !_s.MusicEnabled || !IsVisible || _isExpanded || _hover || _dragOffset is not null)
        {
            return;
        }
        View.ShowPage(IslandPage.Music, byClick: false);
        Expand(pinned: false);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    internal static ImageSource? DecodeArt(byte[]? bytes)
    {
        if (bytes is null)
        {
            return null;
        }
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 360; // The dashboard shows it at 230 DIPs; still small in memory.
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            return null; // Not an image WPF can read: show the placeholder.
        }
    }

    /// <summary>The picture's main colour, read from a copy of about 32 x 32 pixels.</summary>
    internal static string? ColorOf(BitmapSource? art)
    {
        if (art is null)
        {
            return null;
        }
        double scale = 32.0 / Math.Max(art.PixelWidth, art.PixelHeight);
        BitmapSource small = scale < 1 ? new TransformedBitmap(art, new ScaleTransform(scale, scale)) : art;
        var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return ArtColor.Pick(pixels);
    }

    void StopMusic()
    {
        foreach (var timer in new[] { _progressTimer, _barsTimer, _peekTimer, _musicGoneTimer })
        {
            timer.Stop();
        }
        _media.Dispose();
        _meter.Dispose();
    }
}
