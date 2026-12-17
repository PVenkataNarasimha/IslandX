using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>The closed island: the time, or the playing song, and a running focus timer or the battery's dot beside it.</summary>
sealed class CompactView : Grid
{
    readonly Ui _ui;
    readonly Border _art;
    readonly TextBlock _text, _focus;
    readonly StackPanel _bars;
    readonly Ellipse _dot = new() { Width = 7, Height = 7, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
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
        foreach (double h in new[] { 7.0, 13, 10, 6 })
        {
            _bars.Children.Add(new Rectangle { Width = 2.5, Height = h, RadiusX = 1.2, RadiusY = 1.2, VerticalAlignment = VerticalAlignment.Center });
        }
        var end = new StackPanel { Orientation = Orientation.Horizontal, Children = { _bars, _focus, _dot } };
        SetColumn(_text, 1);
        SetColumn(end, 2);
        Children.AddRange([_art, _text, end]);
        SetMusic(null, null, ui.Accent);
        SetFocus(null);
    }

    /// <summary>The width that fits what it shows now.</summary>
    public double NeededWidth => (_track is null ? _ui.Theme.CompactWidth : Math.Max(_ui.Theme.CompactWidth, 220)) + (_focus.IsVisible ? 52 : 0);

    public void SetTime(string time)
    {
        _time = time;
        ShowText();
    }

    public void SetMusic(Track? t, Bitmap? art, IBrush color)
    {
        _track = t;
        _art.IsVisible = t is not null;
        _art.Background = art is null ? _ui.Hover : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        _bars.IsVisible = t is not null;
        _bars.Opacity = t?.IsPlaying == true ? 1 : 0.35;
        foreach (Rectangle bar in _bars.Children.Cast<Rectangle>())
        {
            bar.Fill = color;
        }
        ShowText();
    }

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
        _text.Text = _track is null ? _time : _track.Title.Length > 0 ? _track.Title : _track.Artist;
        _text.HorizontalAlignment = _track is null ? HorizontalAlignment.Center : HorizontalAlignment.Left;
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

    /// <param name="picture">Instead of the icon.</param>
    public void Show(string icon, string text, double? level = null, Bitmap? picture = null)
    {
        _icon.Content = picture is null ? Ui.Icon(icon, _ui.Text, 16)
            : new Border { Width = PictureWidth, Height = Height - 12, CornerRadius = new CornerRadius(5), Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill } };
        _text.Text = text;
        _bar.IsVisible = level is not null;
        _bar.Value = level ?? 0;
        SetDock(_text, level is null ? Dock.Left : Dock.Right);
        _text.Measure(Avalonia.Size.Infinity);
        Width = level is null ? Math.Clamp(Math.Ceiling(_text.DesiredSize.Width) + (picture is null ? 34 : 18 + PictureWidth), MinWidthShown, MaxWidthShown) : MinWidthShown; // The icon's room, and the text.
    }
}
