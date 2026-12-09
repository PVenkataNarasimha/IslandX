using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// The dashboard's Music page: big art, title, the app it plays from, a progress bar you can
/// click or drag (when the app allows seeking), and previous / play / next.
/// </summary>
public partial class DashboardView
{
    /// <summary>The user clicked or dragged the progress bar: the chosen point (0..1).</summary>
    public event Action<double>? MediaSeek;

    MediaInfo? _musicShown;
    bool _musicSeeking;

    void InitMusicPage()
    {
        MusicPagePlay.Click += (_, _) => MediaPlayPause?.Invoke();
        MusicPagePrev.Click += (_, _) => MediaPrevious?.Invoke();
        MusicPageNext.Click += (_, _) => MediaNext?.Invoke();
        MusicPageTrack.MouseLeftButtonDown += (_, e) =>
        {
            if (_musicShown?.CanSeek != true)
            {
                return;
            }
            _musicSeeking = MusicPageTrack.CaptureMouse();
            ShowSeek(e);
            e.Handled = true;
        };
        MusicPageTrack.MouseMove += (_, e) =>
        {
            if (_musicSeeking)
            {
                ShowSeek(e);
            }
        };
        MusicPageTrack.MouseLeftButtonUp += (_, e) =>
        {
            if (!_musicSeeking)
            {
                return;
            }
            _musicSeeking = false;
            MusicPageTrack.ReleaseMouseCapture();
            MediaSeek?.Invoke(SeekFraction(e));
            e.Handled = true;
        };
        MusicPageTrack.LostMouseCapture += (_, _) => _musicSeeking = false;
        MusicPageTrack.SizeChanged += (_, _) => SetMusicProgress(DateTimeOffset.Now);
    }

    double SeekFraction(MouseEventArgs e) =>
        MusicPageTrack.ActualWidth > 0 ? Math.Clamp(e.GetPosition(MusicPageTrack).X / MusicPageTrack.ActualWidth, 0, 1) : 0;

    void ShowSeek(MouseEventArgs e) => MusicPageFill.Width = SeekFraction(e) * MusicPageTrack.ActualWidth;

    void SetMusicPage(MediaInfo? m, ImageSource? art)
    {
        _musicShown = m;
        if (m is null)
        {
            MusicPageArt.Background = _hover;
            MusicPageArtGlyph.Visibility = Visibility.Visible;
            return;
        }
        MusicPageArt.Background = art is null ? _hover : Frozen(new ImageBrush(art) { Stretch = Stretch.UniformToFill });
        MusicPageArtGlyph.Visibility = Vis(art is null);
        MusicPageSourceText.Text = m.AppName.Length > 0 ? $"Playing from {m.AppName}" : "Now playing";
        MusicPageTitle.Text = m.Title.Length > 0 ? m.Title : "Unknown title";
        MusicPageArtist.Text = m.Artist;
        MusicPageArtist.Visibility = Vis(m.Artist.Length > 0);
        MusicPagePlay.Content = m.IsPlaying ? "" : "";
        AutomationProperties.SetName(MusicPagePlay, m.IsPlaying ? "Pause" : "Play");
        MusicPagePlay.IsEnabled = m.CanPlayPause;
        MusicPagePrev.IsEnabled = m.CanPrevious;
        MusicPageNext.IsEnabled = m.CanNext;
        MusicPageTrack.Cursor = m.CanSeek ? Cursors.Hand : null;
        SetMusicProgress(DateTimeOffset.Now);
    }

    /// <summary>Moves the progress bar and times (each second while the page is open).</summary>
    public void SetMusicProgress(DateTimeOffset now)
    {
        if (_musicShown is not { } m || _musicSeeking)
        {
            return;
        }
        var timeline = m.Timeline;
        bool known = timeline.HasDuration;
        MusicPageTrack.Visibility = Vis(known);
        MusicPageElapsed.Visibility = MusicPageRemaining.Visibility = Vis(known);
        if (!known)
        {
            return;
        }
        var at = timeline.At(now);
        MusicPageFill.Width = Math.Clamp(timeline.Fraction(now), 0, 1) * Math.Max(0, MusicPageTrack.ActualWidth);
        MusicPageElapsed.Text = IslandX.Core.MediaTimeline.Format(at);
        MusicPageRemaining.Text = "-" + IslandX.Core.MediaTimeline.Format(timeline.Duration - at);
    }
}
