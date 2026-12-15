using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace IslandX.App;

/// <summary>
/// Short one-off movements for things that change inside the island (a page, a song's title). Each runs
/// for a fraction of a second and then holds nothing: no clock is left and the element is back at its
/// own values. Callers skip them under Reduced or Off motion.
/// </summary>
static class Motion
{
    /// <summary>Like the island's springs: about 60 fps at most, also on a 144 Hz display.</summary>
    const int FrameRate = 60;

    /// <summary>The island's animation speed: 1 = normal, 2 = twice as fast.</summary>
    public static double Speed { get; set; } = 1;

    /// <summary>A new song: its title slides in and its picture fades over the last one's.</summary>
    const int SongMs = 380;
    const double SongShift = 16;

    static readonly IEasingFunction EaseOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>Slides an element to its place from <paramref name="fromX"/> DIPs aside, while it fades in.</summary>
    public static void SlideIn(UIElement element, double fromX, int milliseconds)
    {
        if (element.RenderTransform is not TranslateTransform { IsFrozen: false } shift)
        {
            element.RenderTransform = shift = new TranslateTransform();
        }
        shift.BeginAnimation(TranslateTransform.XProperty, Ease(fromX, 0, milliseconds));
        element.BeginAnimation(UIElement.OpacityProperty, Ease(0, 1, milliseconds));
    }

    /// <summary>The texts of a new song slide in together.</summary>
    public static void NewSong(params ReadOnlySpan<UIElement> texts)
    {
        foreach (var text in texts)
        {
            SlideIn(text, SongShift, SongMs);
        }
    }

    /// <summary>
    /// Shows a picture as <paramref name="frame"/>'s background. With <paramref name="fade"/> the old one
    /// lies on top of it and fades out, so the frame never shows through in between.
    /// </summary>
    public static void ShowPicture(Border frame, Brush picture, bool fade)
    {
        var old = frame.Background;
        frame.Background = picture;
        if (!fade || old is null || ReferenceEquals(old, picture))
        {
            return;
        }
        var cover = CoverOf(frame);
        cover.Background = old;
        var gone = Ease(1, 0, SongMs);
        gone.Completed += (_, _) =>
        {
            if (ReferenceEquals(cover.Background, old))
            {
                cover.Background = null; // The old picture isn't kept in memory.
            }
        };
        cover.BeginAnimation(UIElement.OpacityProperty, gone);
    }

    /// <summary>The layer over a frame's content that holds the old picture; made the first time it is needed.</summary>
    static Border CoverOf(Border frame)
    {
        if (frame.Child is Grid { Children: [.., Border { Tag: nameof(CoverOf) } made] })
        {
            return made;
        }
        var cover = new Border { Tag = nameof(CoverOf), CornerRadius = frame.CornerRadius, Opacity = 0, IsHitTestVisible = false };
        var layers = new Grid();
        if (frame.Child is { } content)
        {
            frame.Child = null;
            layers.Children.Add(content);
        }
        layers.Children.Add(cover);
        frame.Child = layers;
        return cover;
    }

    /// <summary>Puts an element in its place at once, ending a <see cref="SlideIn"/> that still runs.</summary>
    public static void Stop(UIElement element)
    {
        if (element.RenderTransform is TranslateTransform { IsFrozen: false } shift)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
        }
        element.BeginAnimation(UIElement.OpacityProperty, null);
    }

    /// <summary>From one value to another, slowing down, then gone: the property's own value shows again, so set that to <paramref name="to"/>.</summary>
    public static DoubleAnimation Ease(double from, double to, int milliseconds)
    {
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds / Speed)) { EasingFunction = EaseOut, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(a, FrameRate);
        return a;
    }

    static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
