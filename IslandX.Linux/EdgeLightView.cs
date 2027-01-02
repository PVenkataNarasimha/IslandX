using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using IslandX.Core;

namespace IslandX.Linux;

/// <summary>
/// The edge light: a light that runs along the island's outline when something happens, or all the time.
/// It lies over the island and is redrawn about 30 times a second, only while it runs.
/// </summary>
sealed class EdgeLightView : Control
{
    /// <summary>The line lies this far inside the edge, so the island's dark fill is behind it, not the desktop.</summary>
    const double Line = 2, Glow = 7, Step = 2, Inset = 3;

    readonly DispatcherTimer _frame = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Stopwatch _since = new();
    EdgeLightStyle _style;
    EdgeLightSpeed _speed;
    bool _on, _always;
    double _intensity = 1;
    Pen _line = new(Brushes.White, Line), _glow = new(Brushes.White, Glow);

    public EdgeLightView()
    {
        IsHitTestVisible = false;
        _frame.Tick += (_, _) =>
        {
            if (!_always && _since.Elapsed.TotalSeconds > EdgeLightTrack.ShowSeconds(_style, _speed) + EdgeLightTrack.FadeSeconds)
            {
                Stop();
                return;
            }
            InvalidateVisual();
        };
    }

    /// <summary>The island's corners, as they are drawn now.</summary>
    public double Radius { get; set; }

    /// <summary>Away from the top of the screen: the light runs along the top, too.</summary>
    public bool Floats { get; set; }

    bool Running => _frame.IsEnabled;

    /// <summary>The settings; <paramref name="always"/> runs it until it is turned off.</summary>
    public void Set(bool on, EdgeLightStyle style, EdgeLightSpeed speed, bool always, string color, int intensity)
    {
        bool restart = Running && (style != _style || speed != _speed);
        bool wasAlways = _always;
        (_on, _style, _speed, _always) = (on, style, speed, always);
        _intensity = Math.Clamp(intensity, 10, 100) / 100.0;
        var brush = new SolidColorBrush(Color.Parse(Values.Valid(color, "#FFFFFF")));
        _line = new Pen(brush, Line, lineCap: PenLineCap.Round);
        _glow = new Pen(brush, Glow, lineCap: PenLineCap.Round);
        if (!on || (wasAlways && !always))
        {
            Stop();
        }
        else if (always && (!Running || restart))
        {
            Start();
        }
        InvalidateVisual();
    }

    /// <summary>Something happened, or the mouse came over the island: one showing of the light.</summary>
    public void Flash()
    {
        if (_on && !_always)
        {
            Start();
        }
    }

    /// <summary>Runs it again when it is set to run all the time (the island was hidden).</summary>
    public void Resume()
    {
        if (_on && _always && !Running)
        {
            Start();
        }
    }

    public void Stop()
    {
        _frame.Stop();
        _since.Reset();
        InvalidateVisual();
    }

    void Start()
    {
        _since.Restart();
        _frame.Start();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height, inset = Inset;
        if (!Running || w < 4 || h < 4)
        {
            return;
        }
        double length = EdgeLightTrack.Length(w, h, Radius, inset, Floats), seconds = _since.Elapsed.TotalSeconds;
        var (lit, brightness) = EdgeLightTrack.Frame(_style, _speed, seconds, length);
        if (!_always)
        {
            brightness *= EdgeLightTrack.Fade(seconds, EdgeLightTrack.ShowSeconds(_style, _speed));
        }
        brightness *= _intensity;
        if (brightness <= 0.01)
        {
            return;
        }
        foreach (var (from, to) in lit)
        {
            var path = Path(from, to, w, h, inset);
            using (context.PushOpacity(0.3 * brightness))
            {
                context.DrawGeometry(null, _glow, path);
            }
            using (context.PushOpacity(brightness))
            {
                context.DrawGeometry(null, _line, path);
            }
        }
    }

    /// <summary>The outline from <paramref name="from"/> to <paramref name="to"/>, in short straight steps.</summary>
    StreamGeometry Path(double from, double to, double w, double h, double inset)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        Point At(double s)
        {
            var (x, y) = EdgeLightTrack.At(s, w, h, Radius, inset, Floats);
            return new Point(x, y);
        }
        c.BeginFigure(At(from), false);
        for (double s = from + Step; s < to; s += Step)
        {
            c.LineTo(At(s));
        }
        c.LineTo(At(to));
        c.EndFigure(false);
        return g;
    }
}
