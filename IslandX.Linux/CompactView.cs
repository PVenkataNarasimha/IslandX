using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>How urgent what stays on the island is: a meeting to come, a call, a call with the microphone off.</summary>
enum LiveTone { Accent, Busy, Bad }

/// <summary>The closed island: the time, the playing song, or a call or meeting (see <see cref="SetLive"/>), and a running focus timer or the battery's dot beside it.</summary>
sealed class CompactView : Grid
{
    readonly Ui _ui;
    readonly Border _art;
    readonly TextBlock _text, _focus;
    readonly StackPanel _bars;
    readonly Ellipse _dot = new() { Width = 7, Height = 7, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    readonly Ellipse _unread;
    readonly ContentControl _icon = new() { Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    readonly TextBlock _value;
    readonly DispatcherTimer _wave = new() { Interval = TimeSpan.FromMilliseconds(80) };
    static readonly double[] Resting = [7, 13, 10, 6];
    (string Icon, string Text, LiveTone Tone)? _live;
    string _time = "";
    Track? _track;

    public CompactView(Ui ui)
    {
        _ui = ui;
        ColumnDefinitions = new("Auto,*,Auto");
        Margin = new Thickness(10, 0);
        double size = Math.Max(14, ui.Theme.CompactHeight - 12);
        _art = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _text = ui.Label(13, ui.Text, FontWeight.SemiBold);
        _focus = ui.Label(13, ui.Accent, FontWeight.SemiBold);
        _focus.Margin = new Thickness(8, 0, 0, 0);
        _bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (double h in Resting)
        {
            _bars.Children.Add(new Rectangle { Width = 2.5, Height = h, RadiusX = 1.2, RadiusY = 1.2, VerticalAlignment = VerticalAlignment.Center });
        }
        _wave.Tick += (_, _) => Wave();
        _value = ui.Label(13, ui.Accent, FontWeight.SemiBold);
        _value.Margin = new Thickness(8, 0, 0, 0);
        _value.IsVisible = false;
        _unread = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Fill = ui.Accent };
        var end = new StackPanel { Orientation = Orientation.Horizontal, Children = { _bars, _value, _focus, _unread, _dot } };
        SetColumn(_text, 1);
        SetColumn(end, 2);
        Children.AddRange([_art, _icon, _text, end]);
        SetMusic(null, null, ui.Accent);
        SetFocus(null);
    }

    /// <summary>The width that fits what it shows now.</summary>
    public double NeededWidth => (_live is not null ? Math.Max(_ui.Theme.CompactWidth, 250) : _track is null ? _ui.Theme.CompactWidth : Math.Max(_ui.Theme.CompactWidth, 220)) + (_focus.IsVisible ? 52 : 0);

    public void SetTime(string time)
    {
        _time = time;
        ShowText();
    }

    public void SetMusic(Track? t, Bitmap? art, IBrush color)
    {
        _track = t;
        _art.Background = art is null ? _ui.Hover : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        _bars.Opacity = t?.IsPlaying == true ? 1 : 0.35;
        foreach (Rectangle bar in _bars.Children.Cast<Rectangle>())
        {
            bar.Fill = color;
        }
        ShowText();
    }

    /// <summary>A call, or the next meeting, instead of the song or the time; null when there is none.</summary>
    /// <param name="value">How long, or how soon.</param>
    public void SetLive(string? icon, string text = "", string value = "", LiveTone tone = LiveTone.Accent)
    {
        var before = _live;
        _live = icon is null ? null : (icon, text, tone);
        _value.Text = value;
        if (_live == before)
        {
            return; // Every second of a call.
        }
        _value.Foreground = tone switch { LiveTone.Busy => Brushes.Orange, LiveTone.Bad => Brushes.IndianRed, _ => _ui.Accent };
        _icon.Content = icon is null ? null : Ui.Icon(icon, _value.Foreground, 15);
        ShowText();
    }

    /// <summary>
    /// The bars move while a song plays and the closed island shows it. They don't follow the sound itself:
    /// on Ubuntu that would mean recording what the speakers play, and the desktop would show a recording.
    /// </summary>
    public void Animate(bool on)
    {
        if (on == _wave.IsEnabled)
        {
            return;
        }
        _wave.IsEnabled = on;
        if (!on)
        {
            for (int i = 0; i < Resting.Length; i++)
            {
                ((Rectangle)_bars.Children[i]).Height = Resting[i];
            }
        }
    }

    /// <summary>Each bar takes a small step up or down, as a level meter does.</summary>
    void Wave()
    {
        foreach (Rectangle bar in _bars.Children.Cast<Rectangle>())
        {
            bar.Height = Math.Clamp(bar.Height + Random.Shared.Next(-4, 5), 3, 15);
        }
    }

    /// <summary>A dot for notifications nobody saw yet.</summary>
    public void SetUnread(bool any) => _unread.IsVisible = any;

    /// <summary>"24:59" while a timer runs, else null.</summary>
    public void SetFocus(string? time)
    {
        _focus.IsVisible = time is not null;
        _focus.Text = time;
    }

    /// <summary>Green while charging, red when low.</summary>
    public void SetBattery(BatteryState b, int low)
    {
        _dot.IsVisible = low > 0 || b.Charging;
        _dot.Fill = low > 0 ? Brushes.IndianRed : Brushes.MediumSeaGreen;
    }

    void ShowText()
    {
        bool live = _live is not null, song = !live && _track is not null;
        _art.IsVisible = _bars.IsVisible = song;
        _icon.IsVisible = _value.IsVisible = live;
        _text.Text = _live is { } l ? l.Text : _track is null ? _time : _track.Title.Length > 0 ? _track.Title : _track.Artist;
        _text.HorizontalAlignment = live || song ? HorizontalAlignment.Left : HorizontalAlignment.Center;
    }
}

/// <summary>A message for a moment: a level bar for the volume, or a line of text.</summary>
sealed class MessageView : DockPanel
{
    const double MinWidthShown = 270, MaxWidthShown = 440, PictureWidth = 44;

    readonly Ui _ui;
    readonly ContentControl _icon = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    readonly TextBlock _text;
    readonly LevelBar _bar;
    DispatcherTimer? _filling;

    public MessageView(Ui ui)
    {
        _ui = ui;
        Width = MinWidthShown;
        Height = ui.Theme.CompactHeight + 6;
        _text = ui.Label(13, ui.Text, FontWeight.Medium);
        _text.Margin = new Thickness(10, 0, 16, 0);
        _bar = new LevelBar { Fill = ui.Text, Track = ui.Hover, IsHitTestVisible = false, Focusable = false, Margin = new Thickness(10, 0, 0, 0) };
        SetDock(_icon, Dock.Left);
        Children.AddRange([_icon, _text, _bar]);
    }

    /// <summary>The level bar fills from empty to <paramref name="level"/>, as a battery taking charge.</summary>
    public void FillUp(double level)
    {
        _filling?.Stop();
        var start = DateTime.UtcNow;
        _bar.Value = 0;
        _filling = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _filling.Tick += (_, _) =>
        {
            double t = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / 900);
            _bar.Value = level * (1 - Math.Pow(1 - t, 3)); // Fast at first, settling at the level.
            if (t >= 1)
            {
                _filling.Stop();
            }
        };
        _filling.Start();
    }

    /// <param name="picture">Instead of the icon.</param>
    /// <param name="color">A colour of the user's for the text, made readable on the theme.</param>
    public void Show(string icon, string text, double? level = null, Bitmap? picture = null, string? color = null)
    {
        var brush = color is null ? _ui.Text : Ui.Brush(ArtColor.Readable(color, _ui.Theme.BackgroundColor));
        _text.Foreground = brush;
        _filling?.Stop();
        _icon.Content = picture is null ? Ui.Icon(icon, brush, 16)
            : new Border { Width = PictureWidth, Height = Height - 12, CornerRadius = new CornerRadius(5), Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill } };
        _text.Text = text;
        _bar.IsVisible = level is not null;
        _bar.Value = level ?? 0;
        SetDock(_text, level is null ? Dock.Left : Dock.Right);
        _text.Measure(Avalonia.Size.Infinity);
        Width = level is null ? Math.Clamp(Math.Ceiling(_text.DesiredSize.Width) + (picture is null ? 34 : 18 + PictureWidth), MinWidthShown, MaxWidthShown) : MinWidthShown; // The icon's room, and the text.
    }
}
