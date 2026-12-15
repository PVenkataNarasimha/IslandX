using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// The edge light (lights running along the outline), the Minimal arrow and the music bar colour.
/// The light is a dash pattern moved along the outline; it is animated only while it runs,
/// capped at 30 frames a second, because every frame redraws the layered window in software.
/// </summary>
public partial class IslandView
{
    const double EdgeLine = 2, EdgeGlow = 7;

    bool _edgeOn, _edgeAlways, _edgeRunning;
    EdgeLightStyle _edgeStyle;
    EdgeLightSpeed _edgeSpeed;
    double _edgeIntensity = 1;
    Brush _edgeBrush = Brushes.White;
    double _edgeW, _edgeH, _edgeR;
    readonly DispatcherTimer _edgeEnd = new();
    bool _minimal;
    string _barColor = "";

    /// <summary>Settings for the light. <paramref name="always"/> runs it until it is turned off.</summary>
    public void SetEdgeLight(bool on, EdgeLightStyle style, string color, int intensity, EdgeLightSpeed speed, bool always)
    {
        bool restart = _edgeRunning && (style != _edgeStyle || speed != _edgeSpeed);
        _edgeOn = on;
        _edgeStyle = style;
        _edgeSpeed = speed;
        _edgeAlways = always;
        _edgeIntensity = Math.Clamp(intensity, 10, 100) / 100.0;
        _edgeBrush = Brush(Values.Valid(color, "#FFFFFF"));
        foreach (var p in EdgePaths)
        {
            p.Stroke = _edgeBrush;
        }
        if (!on)
        {
            StopEdge();
            return;
        }
        if (always && (!_edgeRunning || restart))
        {
            StartEdge(forever: true);
        }
        else if (!always && _edgeRunning && _edgeEnd.IsEnabled == false)
        {
            StopEdge(); // Was running for ever: now only on events.
        }
        else if (restart)
        {
            StartEdge(forever: always);
        }
        if (_edgeRunning)
        {
            EdgeCanvas.Opacity = _edgeIntensity;
        }
    }

    /// <summary>An activity appeared or the pointer came over the island: one pass of the light (On events mode).</summary>
    public void FlashEdge()
    {
        if (_edgeOn && !_edgeAlways && !_reducedMotion)
        {
            StartEdge(forever: false);
        }
    }

    /// <summary>Stops the light at once (hidden island, turned off).</summary>
    public void StopEdge()
    {
        _edgeEnd.Stop();
        _edgeRunning = false;
        EdgeCanvas.BeginAnimation(OpacityProperty, null);
        foreach (var p in EdgePaths)
        {
            p.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);
            p.BeginAnimation(OpacityProperty, null);
        }
        EdgeCanvas.Visibility = Visibility.Collapsed;
    }

    /// <summary>The light is on and set to run all the time, but is not running (after the island was hidden).</summary>
    public bool EdgeShouldRun => _edgeOn && _edgeAlways && !_edgeRunning;

    Path[] EdgePaths => [EdgeLineA, EdgeLineB, EdgeGlowA, EdgeGlowB];

    double EdgePass => _edgeSpeed switch { EdgeLightSpeed.Slow => 4.5, EdgeLightSpeed.Fast => 1.8, _ => 3.0 };

    void StartEdge(bool forever)
    {
        StopEdge();
        _edgeRunning = true;
        EdgeCanvas.Visibility = Visibility.Visible;
        EdgeCanvas.Opacity = _edgeIntensity;
        _edgeW = -1; // Build the outline for the current size.
        BuildEdge(Pill.Width, Pill.Height);
        var pass = TimeSpan.FromSeconds(EdgePass);
        bool twin = _edgeStyle == EdgeLightStyle.TwinComets;
        foreach (var p in EdgePaths)
        {
            bool second = p == EdgeLineB || p == EdgeGlowB;
            p.Visibility = second && !twin ? Visibility.Collapsed : Visibility.Visible;
            if (_edgeStyle == EdgeLightStyle.Breathe)
            {
                bool glow = p == EdgeGlowA || p == EdgeGlowB;
                var breathe = new DoubleAnimation(glow ? 0.05 : 0.15, glow ? 0.4 : 1, pass)
                {
                    AutoReverse = true,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                    RepeatBehavior = forever ? RepeatBehavior.Forever : new RepeatBehavior(1),
                };
                Timeline.SetDesiredFrameRate(breathe, 30);
                p.BeginAnimation(OpacityProperty, breathe);
                continue;
            }
            var (from, to) = ((double, double))(p.Tag ?? (0.0, 0.0));
            var move = new DoubleAnimation(from, to, pass)
            {
                AutoReverse = twin,
                EasingFunction = twin ? new SineEase { EasingMode = EasingMode.EaseInOut } : null,
                RepeatBehavior = forever ? RepeatBehavior.Forever : new RepeatBehavior(1),
            };
            Timeline.SetDesiredFrameRate(move, 30);
            p.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, move);
        }
        if (!forever)
        {
            // One pass (twin: there and back; breathe: in and out), then fade away and stop.
            _edgeEnd.Interval = TimeSpan.FromSeconds(EdgePass * (twin || _edgeStyle == EdgeLightStyle.Breathe ? 2 : 1));
            _edgeEnd.Tick -= OnEdgeEnd;
            _edgeEnd.Tick += OnEdgeEnd;
            _edgeEnd.Start();
        }
    }

    void OnEdgeEnd(object? sender, EventArgs e)
    {
        _edgeEnd.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(350));
        Timeline.SetDesiredFrameRate(fade, 30);
        fade.Completed += (_, _) =>
        {
            if (!_edgeEnd.IsEnabled && !_edgeAlways)
            {
                StopEdge();
            }
        };
        EdgeCanvas.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Called every frame: rebuilds the outline only when the island's size or rounding changed.</summary>
    void EdgeFrame(double w, double h)
    {
        if (_edgeRunning)
        {
            BuildEdge(w, h);
        }
    }

    void BuildEdge(double w, double h)
    {
        double r = Pill.CornerRadius.BottomLeft;
        if (Math.Abs(w - _edgeW) < 0.5 && Math.Abs(h - _edgeH) < 0.5 && Math.Abs(r - _edgeR) < 0.5)
        {
            return;
        }
        (_edgeW, _edgeH, _edgeR) = (w, h, r);
        bool twin = _edgeStyle == EdgeLightStyle.TwinComets;
        bool notch = _shape != IslandShape.Island;
        foreach (var (path, thickness, first) in new[] { (EdgeLineA, EdgeLine, true), (EdgeGlowA, EdgeGlow, true), (EdgeLineB, EdgeLine, false), (EdgeGlowB, EdgeGlow, false) })
        {
            if (!first && !twin)
            {
                continue;
            }
            double i = EdgeLine / 2; // Both strokes follow the line just inside the edge.
            var (geometry, length) = twin ? Half(w, h, r, i, notch, left: first) : Full(w, h, r, i, notch);
            path.Data = geometry;
            path.StrokeThickness = thickness;
            path.Opacity = thickness == EdgeGlow ? 0.3 : 1;
            if (_edgeStyle == EdgeLightStyle.Breathe)
            {
                path.StrokeDashArray = null;
                continue;
            }
            // Dash lengths are in stroke widths. One lit dash, then a gap as long as the path.
            double lit = length * (twin ? 0.4 : 0.24);
            path.StrokeDashArray = new DoubleCollection { lit / thickness, length / thickness };
            path.Tag = (lit / thickness, (lit - (twin ? length : lit + length)) / thickness);
        }
    }

    static (Geometry, double) Full(double w, double h, double r, double i, bool notch)
    {
        double rr = Math.Max(0, r - i);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            if (notch)
            {
                // Down the left side, along the bottom, up the right side (no line along the screen edge).
                c.BeginFigure(new Point(i, 0), false, false);
                c.LineTo(new Point(i, h - r), true, false);
                c.ArcTo(new Point(r, h - i), new Size(rr, rr), 0, false, SweepDirection.Counterclockwise, true, false);
                c.LineTo(new Point(w - r, h - i), true, false);
                c.ArcTo(new Point(w - i, h - r), new Size(rr, rr), 0, false, SweepDirection.Counterclockwise, true, false);
                c.LineTo(new Point(w - i, 0), true, false);
            }
            else
            {
                c.BeginFigure(new Point(w / 2, i), false, true);
                c.LineTo(new Point(w - r, i), true, false);
                c.ArcTo(new Point(w - i, r), new Size(rr, rr), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(w - i, h - r), true, false);
                c.ArcTo(new Point(w - r, h - i), new Size(rr, rr), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(r, h - i), true, false);
                c.ArcTo(new Point(i, h - r), new Size(rr, rr), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(i, r), true, false);
                c.ArcTo(new Point(r, i), new Size(rr, rr), 0, false, SweepDirection.Clockwise, true, false);
            }
        }
        g.Freeze();
        double length = notch
            ? 2 * Math.Max(0, h - r) + Math.Max(0, w - 2 * r) + Math.PI * rr
            : 2 * Math.Max(0, w - 2 * r) + 2 * Math.Max(0, h - 2 * r) + 2 * Math.PI * rr;
        return (g, Math.Max(1, length));
    }

    /// <summary>One side for Twin comets: from the top (a top corner, or the top middle) down to the bottom middle.</summary>
    static (Geometry, double) Half(double w, double h, double r, double i, bool notch, bool left)
    {
        double rr = Math.Max(0, r - i);
        double x(double v) => left ? v : w - v; // Mirror for the right side.
        var sweep = left ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
        var g = new StreamGeometry();
        double length;
        using (var c = g.Open())
        {
            if (notch)
            {
                c.BeginFigure(new Point(x(i), 0), false, false);
                length = Math.Max(0, h - r) + Math.PI * rr / 2 + Math.Max(0, w / 2 - r);
            }
            else
            {
                c.BeginFigure(new Point(w / 2, i), false, false);
                c.LineTo(new Point(x(r), i), true, false);
                c.ArcTo(new Point(x(i), r), new Size(rr, rr), 0, false, sweep, true, false);
                length = Math.Max(0, w / 2 - r) + Math.PI * rr + Math.Max(0, h - 2 * r) + Math.Max(0, w / 2 - r);
            }
            c.LineTo(new Point(x(i), h - r), true, false);
            c.ArcTo(new Point(x(r), h - i), new Size(rr, rr), 0, false, sweep, true, false);
            c.LineTo(new Point(w / 2, h - i), true, false);
        }
        g.Freeze();
        return (g, Math.Max(1, length));
    }

    // Minimal presence and the music bars' colour

    public void SetMinimal(bool minimal) => _minimal = minimal;

    /// <summary>Line, or Minimal at rest: a bare bar or tab with nothing inside (the arrow for Minimal).</summary>
    bool BareAtRest(double h) => (_shape == IslandShape.Line || _minimal) && h < 14;

    /// <summary>"" = the album picture's colour while one is set, else the theme's accent.</summary>
    public void SetMusicBarColor(string hex)
    {
        _barColor = hex;
        ApplyBarColor();
    }

    void ApplyBarColor()
    {
        var brush = Brush(Values.IsValid(_barColor) ? _barColor
            : _artColor is { } art ? ArtColor.Readable(art, _theme.BackgroundColor)
            : _theme.AccentColor);
        foreach (Border bar in BarsSmall.Children.Cast<Border>().Concat(BarsLarge.Children.Cast<Border>()))
        {
            bar.Background = brush;
        }
    }
}
