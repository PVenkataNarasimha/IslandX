using Avalonia.Input;
using IslandX.Core;

namespace IslandX.Linux;

/// <summary>
/// Scrolling over the island (not the open dashboard, whose pages scroll) changes the volume; swiping sideways
/// on it (a touchpad or a tilt wheel) skips to the next or previous song while music is on it. Shift and the
/// wheel also swipes, but only under X11: Wayland gives the keys only to the window with the keyboard.
/// </summary>
partial class IslandWindow
{
    readonly IslandGestures _gestures = new();

    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!_s.IslandScroll || _hidden || _face == Face.Dashboard)
        {
            return;
        }
        e.Handled = true;
        if (e.Delta.X != 0 || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            // Avalonia counts scrolling to the left as positive; Shift and the wheel down scrolls to the right.
            Swipe(e.Delta.X != 0 ? -e.Delta.X : -e.Delta.Y);
        }
        else
        {
            ScrollVolume(e.Delta.Y);
        }
    }

    void ScrollVolume(double notchesUp)
    {
        int add = _gestures.Volume(notchesUp);
        if (add == 0 || _volume.Level is not { } level)
        {
            return;
        }
        int now = IslandGestures.Clamp(level, add);
        _volume.Set(now);
        _hoverTimer.Stop(); // The small panel would cover the level; it opens again on the next visit.
        if (_face == Face.Preview)
        {
            Show(Face.Compact);
        }
        Say(Icons.Speaker, $"{now}%", 1.8, now / 100.0);
    }

    void Swipe(double notchesRight)
    {
        int skip = _gestures.Swipe(notchesRight, Environment.TickCount64);
        if (skip != 0 && Music is not null)
        {
            if (skip > 0) _players.Next(); else _players.Previous();
        }
    }
}
