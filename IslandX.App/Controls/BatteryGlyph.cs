using System.Windows;
using System.Windows.Media;

namespace IslandX.App.Controls;

/// <summary>
/// A battery icon: outline, cap, a fill for the level and a bolt while
/// charging. Ported from the earlier C++ version's DrawBatteryIcon, scaled to its size.
/// </summary>
public sealed class BatteryGlyph : FrameworkElement
{
    // The bolt, relative to the body (from the C++ version).
    static readonly Point[] Bolt = [new(0.58, -0.10), new(0.30, 0.58), new(0.49, 0.58), new(0.42, 1.10), new(0.72, 0.40), new(0.53, 0.40)];

    double _level = 1;
    bool _charging;
    Brush _fill = Brushes.White, _outline = Brushes.Gray, _bolt = Brushes.White, _cutout = Brushes.Black;

    /// <summary><paramref name="level"/> is 0..1. <paramref name="cutout"/> (the island's background) rings the bolt.</summary>
    public void Set(double level, bool charging, Brush fill, Brush outline, Brush bolt, Brush cutout)
    {
        _level = Math.Clamp(double.IsFinite(level) ? level : 1, 0, 1);
        _charging = charging;
        (_fill, _outline, _bolt, _cutout) = (fill, outline, bolt, cutout);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }
        double u = h / 11.5; // The C++ icon was drawn 11.5 units tall.
        double cap = 2.2 * u;
        var body = new Rect(0, 0, Math.Max(1, w - cap - u), h);
        double stroke = 1.1 * u;
        var outline = body;
        outline.Inflate(-stroke / 2, -stroke / 2);
        dc.DrawRoundedRectangle(null, new Pen(_outline, stroke), outline, 3 * u, 3 * u);
        dc.DrawRoundedRectangle(_outline, null, new Rect(body.Right + u, h / 2 - h * 0.18, cap - u, h * 0.36), u, u);

        var inner = body;
        inner.Inflate(-2.2 * u, -2.2 * u);
        if (inner.Width > 0 && inner.Height > 0)
        {
            double fillW = Math.Max(1.5 * u, inner.Width * _level);
            dc.DrawRoundedRectangle(_fill, null, new Rect(inner.X, inner.Y, fillW, inner.Height), 1.5 * u, 1.5 * u);
        }

        if (_charging)
        {
            var figure = new PathFigure { StartPoint = At(body, Bolt[0]), IsClosed = true, IsFilled = true };
            for (int i = 1; i < Bolt.Length; i++)
            {
                figure.Segments.Add(new LineSegment(At(body, Bolt[i]), true));
            }
            dc.DrawGeometry(_bolt, new Pen(_cutout, 1.6 * u), new PathGeometry([figure]));
            dc.DrawGeometry(_bolt, null, new PathGeometry([figure])); // Again, so the ring doesn't eat the bolt.
        }
    }

    static Point At(Rect body, Point p) => new(body.X + p.X * body.Width, body.Y + p.Y * body.Height);
}
