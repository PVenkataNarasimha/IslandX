using System.Windows;
using System.Windows.Media;

namespace IslandX.App.Controls;

/// <summary>A progress ring (0..1) drawn clockwise from the top over a faint track.</summary>
public sealed class Ring : FrameworkElement
{
    double _value;
    Brush _arc = Brushes.White, _track = Brushes.Gray;

    public double Thickness { get; set; } = 4;

    public void Set(double value, Brush arc, Brush track)
    {
        value = Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1);
        if (value == _value && ReferenceEquals(arc, _arc) && ReferenceEquals(track, _track))
        {
            return; // Unchanged: no redraw.
        }
        (_value, _arc, _track) = (value, arc, track);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness)
        {
            return;
        }
        double r = (size - Thickness) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(_track, Thickness), center, r, r);
        if (_value <= 0)
        {
            return;
        }
        var pen = new Pen(_arc, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_value >= 0.999)
        {
            dc.DrawEllipse(null, pen, center, r, r);
            return;
        }
        double angle = _value * 2 * Math.PI;
        var start = new Point(center.X, center.Y - r);
        var end = new Point(center.X + r * Math.Sin(angle), center.Y - r * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, _value > 0.5, SweepDirection.Clockwise, true));
        dc.DrawGeometry(null, pen, new PathGeometry([figure]));
    }
}
