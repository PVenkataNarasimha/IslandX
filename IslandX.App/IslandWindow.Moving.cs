using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;
using static IslandX.App.NativeMethods;

namespace IslandX.App;

/// <summary>
/// Where the island is: at the top of the screen, or where the user dragged it (<see cref="Placing"/>). Away from the
/// top, a notch or a line has no edge to grow out of and is an island like any other.
/// </summary>
public partial class IslandWindow
{
    /// <summary>The top left corner of the window on its screen, without the scale.</summary>
    (double X, double Y) _canvas;

    // Dragging: where it was pressed (physical pixels), from there to the island's middle, and where it is now.
    POINT _pressPoint;
    bool _pressed, _dropping;
    (double X, double Y) _grab;
    IslandPlace? _dragPlace;
    DisplayMonitor? _dragMonitor;

    bool Dragging => _dragPlace is not null;

    IslandPlace? CurrentPlace => _dragPlace ?? _s.Place;

    bool AtTop => CurrentPlace?.AtTop != false;

    IslandShape Shape => AtTop ? _s.Shape : IslandShape.Island;

    /// <summary>The top left corner of the island on its screen at a size: the same point stays put while it grows.</summary>
    (double X, double Y) PillAt(double w, double h)
    {
        double top = _s.Shape == IslandShape.Island ? _s.OffsetY : 0; // Notch and Line grow out of the top edge.
        if (_monitor is not { } mon)
        {
            return (0, top);
        }
        if (CurrentPlace is { } place)
        {
            return Placing.Locate(place, Area(mon), w, h, _s.Theme.CompactHeight, top);
        }
        double width = mon.Bounds.Width / mon.Scale;
        return (_s.Anchor switch
        {
            Anchor.Left => _s.OffsetX,
            Anchor.Right => width - _s.OffsetX - w,
            _ => (width - w) / 2 + _s.OffsetX,
        }, top);
    }

    /// <summary>The whole screen down to the taskbar.</summary>
    static FreeArea Area(DisplayMonitor m) => new(
        (m.Work.Left - m.Bounds.Left) / m.Scale, 0, (m.Work.Right - m.Bounds.Left) / m.Scale, (m.Work.Bottom - m.Bounds.Top) / m.Scale);

    /// <summary>
    /// The window, from its screen's top left corner. One size for every state: resizing (and so moving) the window
    /// mid-animation showed its last frame at the new position for a moment, a 100 px jump. While the island is
    /// dragged, it keeps its place in the window for the same reason.
    /// </summary>
    Rect Canvas()
    {
        var t = _s.Theme;
        double margin = t.EffectMargin(); // At least 24: room for the shoulders too.
        double w = MaxContentWidth(), h = Math.Max(IslandView.ActivityHeight(t), t.ExpandedHeight);
        if (_s.DashboardEnabled)
        {
            h = Math.Max(h, DashboardView.DashHeight);
        }
        double x, y, above = margin;
        if (Dragging)
        {
            (x, y) = PillAt(t.CompactWidth, t.CompactHeight);
            x -= (w - t.CompactWidth) / 2;
        }
        else
        {
            (x, y) = PillAt(w, h);
            above = Math.Min(margin, y); // Nothing of it on a screen above this one.
        }
        return new(x - margin, y - above, w + 2 * margin, h + 2 * margin);
    }

    void PlacePill()
    {
        var (x, y) = PillAt(_w.Value, _h.Value);
        View.Margin = new Thickness(x - _canvas.X, y - _canvas.Y, 0, 0);
    }

    // Dragging the closed island, or the preview that opens under the resting pointer: that one closes.

    static void Trace(string t) { try { System.IO.File.AppendAllText(System.IO.Path.Combine(Environment.GetEnvironmentVariable("ISLANDX_DATA_DIR")!, "trace.txt"), $"{Environment.TickCount64 % 1000000} {t}\n"); } catch (System.IO.IOException) { } }

    void OnPress()
    {
        Trace($"press dragging {Dragging} dropping {_dropping} pressed {_pressed} place {CurrentPlace} captured {View.Pill.IsMouseCaptured} expanded {_isExpanded}");
        if (_s.AllowDrag && !_dropping && !_dashboard)
        {
            GetCursorPos(out _pressPoint);
            _pressed = true;
            View.Pill.CaptureMouse(); // Already now: a quick pull is off the small island before its first step is seen.
        }
    }

    void OnDragMove(MouseEventArgs e)
    {
        if (_pressed && e.LeftButton != MouseButtonState.Pressed) Trace("not pressed any more");
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed)
        {
            _pressed = false;
            return;
        }
        GetCursorPos(out POINT p);
        Trace($"move {p.X},{p.Y} dragging {Dragging} dropping {_dropping} pressed {_pressed} place {CurrentPlace} captured {View.Pill.IsMouseCaptured} expanded {_isExpanded}");
        if (!Dragging)
        {
            double scale = _monitor?.Scale ?? 1;
            if ((Math.Abs(p.X - _pressPoint.X) + Math.Abs(p.Y - _pressPoint.Y)) / scale < 6 || _monitor is not { } from)
            {
                return; // Still a click.
            }
            var (x, y) = PillAt(_w.Value, _h.Value);
            double w = _s.Theme.CompactWidth, h = _s.Theme.CompactHeight;
            // Held where it was taken, and within the closed island when it was the larger preview.
            _grab = (Math.Clamp(x + _w.Value / 2 - (_pressPoint.X - from.Bounds.Left) / scale, -w / 2, w / 2),
                Math.Clamp(y + _h.Value / 2 - (_pressPoint.Y - from.Bounds.Top) / scale, -h / 2, h / 2));
            _hoverTimer.Stop();
        }
        if (DisplayMonitors.At(p.X, p.Y, _dragMonitor) is not { } mon)
        {
            return; // The screen just went.
        }
        bool first = !Dragging;
        var shape = Shape;
        _dragMonitor = mon;
        _dragPlace = Placing.At((p.X - mon.Bounds.Left) / mon.Scale + _grab.X, (p.Y - mon.Bounds.Top) / mon.Scale + _grab.Y,
            Area(mon), _s.Theme.CompactWidth, _s.Theme.CompactHeight);
        if (first)
        {
            Collapse(restoreFocus: true);
        }
        if (shape != Shape)
        {
            ApplyShape();
        }
        Reposition();
    }

    /// <summary>Between a notch at the top and an island elsewhere.</summary>
    void ApplyShape()
    {
        View.SetShape(Shape, _s.IdleLayout);
        UpdateTargets();
        SnapToTargets();
        UpdateClock();
    }

    void EndDrag()
    {
        Trace($"end dragging {Dragging} dropping {_dropping} pressed {_pressed} place {CurrentPlace} captured {View.Pill.IsMouseCaptured} expanded {_isExpanded}");
        _pressed = false;
        if (!Dragging || _dropping)
        {
            return;
        }
        View.Pill.ReleaseMouseCapture(); // Comes back here, for nothing.
        if (!Dragging || _dropping)
        {
            return;
        }
        // To open there, the island may need another place in its window. The window moves at once and what is in it a
        // frame later, so the island isn't drawn in between.
        _dropping = true;
        DrawFrame();
        Dispatcher.BeginInvoke(() =>
        {
            var (place, mon) = (_dragPlace, _dragMonitor);
            (_dragPlace, _dragMonitor) = (null, null);
            Moved?.Invoke(s =>
            {
                s.MoveTo(place); Trace($"saved {place} {mon?.Device}");
                if (mon is not null && DisplayMonitors.Resolve(s.Monitor, _activeWindow).Handle != mon.Handle)
                {
                    s.Monitor = mon.IsPrimary ? IslandSettings.PrimaryMonitor : mon.Device;
                }
            });
            Dispatcher.BeginInvoke(() =>
            {
                _dropping = false;
                DrawFrame();
            }, DispatcherPriority.Loaded);
        }, DispatcherPriority.Loaded);
    }

    public bool IsMoved => _s.IsMoved;

    /// <summary>Back to the top middle.</summary>
    public void ResetPlace() => Moved?.Invoke(s => s.MoveTo(null));
}
