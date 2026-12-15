using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>The playing song with its picture, progress and buttons: on the hover panel, bigger on Home, and biggest on the Music page.</summary>
sealed class MusicCard : UserControl
{
    readonly Ui _ui;
    readonly Border _art;
    readonly Control _noArt;
    readonly TextBlock _title, _artist, _at, _left;
    readonly LevelBar _progress;
    readonly Button _play, _previous, _next;
    Track? _track;

    public MusicCard(Ui ui, MediaPlayers players, double artSize)
    {
        _ui = ui;
        bool big = artSize > 60;
        _noArt = Ui.Icon(Icons.Note, ui.Secondary, artSize * 0.4);
        _art = new Border { Width = artSize, Height = artSize, CornerRadius = new CornerRadius(artSize * 0.2), Background = ui.Hover, ClipToBounds = true, Child = _noArt };
        bool page = artSize > 120;
        _title = ui.Label(page ? 22 : big ? 17 : 14, ui.Text, FontWeight.SemiBold);
        _artist = ui.Label(big ? 13 : 12, ui.Secondary);
        _at = ui.Label(11, ui.Secondary);
        _left = ui.Label(11, ui.Secondary);
        _progress = new LevelBar { OnRelease = true, Track = ui.Hover, Margin = new Thickness(8, 0) };
        _progress.Picked += players.Seek;
        Avalonia.Automation.AutomationProperties.SetName(_progress, "Song position");
        _previous = ui.IconButton(Icons.Previous, "Previous", players.Previous, page ? 40 : 32);
        _play = ui.IconButton(Icons.Play, "Play", players.PlayPause, page ? 52 : big ? 42 : 34, filled: true);
        _next = ui.IconButton(Icons.Next, "Next", players.Next, page ? 40 : 32);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Margin = new Thickness(12, 0, 0, 0), Children = { _title, _artist } };
        DockPanel.SetDock(_art, Dock.Left);
        var times = new DockPanel { Margin = new Thickness(0, big ? 12 : 4, 0, 0), Children = { _at, _left, _progress } };
        DockPanel.SetDock(_at, Dock.Left);
        DockPanel.SetDock(_left, Dock.Right);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, big ? 8 : 0, 0, 0),
            Children = { _previous, _play, _next },
        };
        if (page)
        {
            // The picture at the side, everything else next to it.
            names.Margin = default;
            buttons.Margin = new Thickness(0, 14, 0, 0);
            times.Margin = new Thickness(0, 20, 0, 0);
            Content = new DockPanel
            {
                Margin = new Thickness(4, 0),
                Children = { _art, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 0, 0), Children = { names, times, buttons } } },
            };
            return;
        }
        Content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new DockPanel { Children = { _art, names } }, times, buttons } };
    }

    public void Show(Track? t, Bitmap? art, IBrush color)
    {
        _track = t;
        _title.Text = t is null ? "Nothing playing" : t.Title.Length > 0 ? t.Title : "Unknown title";
        _artist.Text = t is null ? "Play music in any app" : string.Join(" · ", new[] { t.Artist, t.AppName }.Where(x => x.Length > 0));
        if (!ReferenceEquals((_art.Background as ImageBrush)?.Source, art) || art is null)
        {
            _art.Background = art is null ? _ui.Hover : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        }
        _noArt.IsVisible = art is null;
        _progress.Fill = color;
        Ui.SetIcon(_play, t?.IsPlaying == true ? Icons.Pause : Icons.Play, t?.IsPlaying == true ? "Pause" : "Play");
        _play.IsEnabled = t?.CanPlayPause ?? false;
        _previous.IsEnabled = t?.CanPrevious ?? false;
        _next.IsEnabled = t?.CanNext ?? false;
        _progress.IsEnabled = t?.CanSeek ?? false;
        Tick();
    }

    /// <summary>Moves the progress on; called every second while it can be seen.</summary>
    public void Tick()
    {
        var now = DateTimeOffset.Now;
        bool timed = _track?.Timeline.HasDuration ?? false;
        _progress.Value = _track?.Timeline.Fraction(now) ?? 0;
        _at.Text = timed ? MediaTimeline.Format(_track!.Timeline.At(now)) : "";
        _left.Text = timed ? "-" + MediaTimeline.Format(_track!.Timeline.Duration - _track.Timeline.At(now)) : "";
    }
}
