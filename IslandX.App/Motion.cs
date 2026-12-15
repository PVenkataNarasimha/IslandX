using System.Windows;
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
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = EaseOut, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(a, FrameRate);
        return a;
    }

    static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
