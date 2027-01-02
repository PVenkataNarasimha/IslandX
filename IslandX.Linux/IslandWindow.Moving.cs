using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// Where the island is: at the top of the screen, below the desktop's own bar, or where the user dragged it
/// (<see cref="Placing"/>). At the top it grows out of the edge; elsewhere it floats, round on all sides.
/// </summary>
partial class IslandWindow
{
    const double DragThreshold = 6;

    /// <summary>The screen it is on, and from Avalonia's units to those of the window's place (<see cref="Os.PlacingScale"/>).</summary>
    Screen? _onScreen;
    double _placing = 1;

    /// <summary>The top left corner of the window on its screen, in Avalonia's units.</summary>
    (double X, double Y) _canvas;

    // Where it was pressed, from there to the middle of the closed island, and where it is now.
    PixelPoint? _pressedAt;
    (double X, double Y) _grab;
    IslandPlace? _dragPlace;
    Screen? _dragScreen;
    bool _dropping;

    bool Dragging => _dragPlace is not null;

    IslandPlace? CurrentPlace => _dragPlace ?? _s.Place;

    bool AtTop => CurrentPlace?.AtTop != false;

    static FreeArea Area(Screen s, double k) => new(
        (s.WorkingArea.X - s.Bounds.X) / k, (s.WorkingArea.Y - s.Bounds.Y) / k, (s.WorkingArea.Right - s.Bounds.X) / k, (s.WorkingArea.Bottom - s.Bounds.Y) / k);

    double ClosedHeight => _s.Theme.CompactHeight;

    /// <summary>The top left corner of the island on its screen at a size: the same point stays put while it grows.</summary>
    (double X, double Y) PillAt(double w, double h)
    {
        if (_onScreen is not { } screen)
        {
            return ((Width - w) / 2, 0);
        }
        var area = Area(screen, _placing);
        if (CurrentPlace is { } place)
        {
            return Placing.Locate(place, area, w, h, ClosedHeight, topGap: 0);
        }
        double width = screen.Bounds.Width / _placing;
        // An earlier version moved it along the top only; never so far that the closed island leaves the screen.
        double room = Math.Max(0, (width - _compact.NeededWidth) / 2);
        return ((width - w) / 2 + Math.Clamp(_s.OffsetX, -room, room), area.Top);
    }

    /// <summary>Puts the window on the screen, large enough for the open island. While it is dragged, the closed one keeps its place in it.</summary>
    void Place()
    {
        if ((_dragScreen ?? Screens.All.FirstOrDefault(s => s.DisplayName is { } name && name == _s.Monitor) ?? Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen)
        {
            return;
        }
        _onScreen = screen;
        double k = _placing = Os.PlacingScale(this, screen), above = AtTop && !Dragging ? 0 : CatchMargin / 2;
        double w = Dragging ? _compact.NeededWidth : Dashboard.DashWidth, h = Dragging ? ClosedHeight : Dashboard.DashHeight;
        var (x, y) = PillAt(w, h);
        // Whole pixels, or what is in the window would be off by a part of one.
        var place = new PixelPoint((int)Math.Round((x - (Width - w) / 2) * k), (int)Math.Round((y - above) * k));
        _canvas = (place.X / k, place.Y / k);
        place += screen.Bounds.Position;
        if (place != Position)
        {
            Position = place;
        }
        PlacePill();
        TakeMouse();
    }

    void PlacePill()
    {
        var (x, y) = PillAt(_w.Value, _h.Value);
        _pill.Margin = new Thickness(x - _canvas.X, y - _canvas.Y, 0, 0);
        double border = _s.Theme.BorderWidth();
        _pill.BorderThickness = new Thickness(border, AtTop ? 0 : border, border, border);
    }

    // Dragging the closed island, or the small panel that opens under the resting mouse: that one closes.

    /// <summary>True when the press may become a drag; the click then happens when the mouse is let go without moving.</summary>
    bool StartDrag(PointerPressedEventArgs e)
    {
        if (!_s.AllowDrag || _dropping)
        {
            return false;
        }
        _pressedAt = _native.Mouse();
        e.Pointer.Capture(_pill);
        return true;
    }

    void OnDragMove()
    {
        if (_pressedAt is not { } start || _dropping)
        {
            return;
        }
        // Not from the event: its place counts from the window, which has moved on since.
        var now = _native.Mouse();
        double w = _compact.NeededWidth, h = ClosedHeight;
        bool first = !Dragging;
        if (first)
        {
            if (Math.Abs(now.X - start.X) + Math.Abs(now.Y - start.Y) < DragThreshold * _placing || _onScreen is not { } from)
            {
                return;
            }
            var (x, y) = PillAt(_w.Value, _h.Value);
            // Held where it was taken, and within the closed island when it was the larger panel.
            _grab = (Math.Clamp(x + _w.Value / 2 - (start.X - from.Bounds.X) / _placing, -w / 2, w / 2),
                Math.Clamp(y + _h.Value / 2 - (start.Y - from.Bounds.Y) / _placing, -h / 2, h / 2));
        }
        if ((Screens.ScreenFromPoint(now) ?? _dragScreen ?? _onScreen) is not { } screen)
        {
            return;
        }
        double k = Os.PlacingScale(this, screen);
        _dragScreen = screen;
        _dragPlace = Placing.At((now.X - screen.Bounds.X) / k + _grab.X, (now.Y - screen.Bounds.Y) / k + _grab.Y, Area(screen, k), w, h);
        if (first)
        {
            _hoverTimer.Stop();
            Show(Face.Compact);
            UpdatePresence();
        }
        Place();
        DrawFrame(); // Round on top or not.
    }

    /// <summary>True when a drag ended (and was saved); false for a plain click.</summary>
    bool EndDrag()
    {
        if (_pressedAt is null)
        {
            return false;
        }
        _pressedAt = null;
        if (!Dragging)
        {
            return false;
        }
        // To open there, the island may need another place in its window. The window moves at once and what is in it a
        // frame later, so the island isn't drawn in between.
        var content = (Control)Content!;
        _dropping = true;
        content.Opacity = 0;
        RequestAnimationFrame(_ => RequestAnimationFrame(_ =>
        {
            var (place, screen) = (_dragPlace, _dragScreen);
            (_dragPlace, _dragScreen) = (null, null);
            ChangeSettings(s =>
            {
                s.MoveTo(place);
                if (screen is not null)
                {
                    s.Monitor = screen.IsPrimary ? IslandSettings.PrimaryMonitor : screen.DisplayName ?? IslandSettings.PrimaryMonitor;
                }
            });
            UpdatePresence();
            RequestAnimationFrame(_ => (content.Opacity, _dropping) = (1, false));
        }));
        return true;
    }

    /// <summary>Back to the top middle.</summary>
    void ResetPlace() => ChangeSettings(s => s.MoveTo(null));
}
