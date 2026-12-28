using Avalonia;
using Avalonia.Animation;
using Avalonia.Input;
using Avalonia.Threading;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// Auto-hide: the closed island fades after a while without anything on it, and comes back for the mouse or a message.
/// Dragging: with Settings > Appearance > Drag on, the closed island can be moved along the top of the screen.
/// </summary>
partial class IslandWindow
{
    const double DragThreshold = 6;

    DispatcherTimer? _idle;
    PixelPoint? _pressedAt;
    int _dragStartOffset;
    bool _dragging;

    /// <summary>From Avalonia's units to those of the window's place (<see cref="Os.PlacingScale"/>).</summary>
    double _placing = 1;

    /// <summary>Called whenever the face or the mouse changes: shows the island, and fades it later when it rests.</summary>
    void UpdatePresence()
    {
        _idle ??= Once(() =>
        {
            if (Resting)
            {
                _pill.Opacity = _s.AutoHideOpacity / 100.0;
            }
        });
        _pill.Transitions ??= [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(400) }];
        _pill.Opacity = 1;
        _idle.Stop();
        if (_s.AutoHide && Resting)
        {
            Start(_idle, _s.AutoHideDelaySeconds * 1000);
        }
    }

    /// <summary>Nothing to see: closed, no message, nobody pointing at it.</summary>
    bool Resting => _face == Face.Compact && !_mouseOver && !_dragging && !_calls.Any;

    // Dragging

    /// <summary>True when the press may become a drag; the click then happens when the mouse is let go without moving.</summary>
    bool StartDrag(PointerPressedEventArgs e)
    {
        if (!_s.AllowDrag || _face != Face.Compact)
        {
            return false;
        }
        _pressedAt = this.PointToScreen(e.GetPosition(this));
        _dragStartOffset = _s.OffsetX;
        _dragging = false;
        e.Pointer.Capture(_pill);
        return true;
    }

    void OnDragMove(PointerEventArgs e)
    {
        if (_pressedAt is not { } start)
        {
            return;
        }
        var now = this.PointToScreen(e.GetPosition(this));
        int dx = now.X - start.X;
        if (!_dragging && Math.Abs(dx) < DragThreshold * _placing)
        {
            return;
        }
        _dragging = true;
        _hoverTimer.Stop();
        _s.OffsetX = _dragStartOffset + (int)Math.Round(dx / _placing);
        Place();
    }

    /// <summary>True when a drag ended (and was saved); false for a plain click.</summary>
    bool EndDrag()
    {
        if (_pressedAt is null)
        {
            return false;
        }
        _pressedAt = null;
        if (!_dragging)
        {
            return false;
        }
        _dragging = false;
        int offset = _s.OffsetX;
        _s.OffsetX = _dragStartOffset;
        ChangeSettings(s => s.OffsetX = offset);
        UpdatePresence();
        return true;
    }
}
