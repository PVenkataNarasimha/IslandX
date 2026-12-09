using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// Edit mode on Home: press on a widget and drag it to any of the 6 places. On a widget, the two
/// swap; on an empty place, it moves there. While hovering, the widget there already slides into
/// the place being emptied, and a dashed outline shows where the dragged one will land.
/// </summary>
public partial class DashboardView
{
    Button? _dragTile;
    int _dragFrom = -1;
    Point _dragStart;
    bool _dragging;
    Rectangle? _dropMark;
    Button? _previewTile;
    int _previewSlot = -1;

    void InitHomeDrag()
    {
        HomePage.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!_editMode || AddWidgetPanel.Visibility == Visibility.Visible || OnEditButton(e.OriginalSource))
            {
                return; // The remove badges and + buttons work as usual.
            }
            var p = e.GetPosition(HomeEditLayer);
            int slot = SlotAt(p);
            if (slot < 0)
            {
                return;
            }
            e.Handled = true; // In edit mode a widget (and its buttons) is moved, not used.
            if (slot >= _widgets.Count || _widgets[slot] == HomeWidgets.Empty || !_homeTiles.TryGetValue(_widgets[slot], out var tile))
            {
                return;
            }
            _dragTile = tile;
            _dragFrom = slot;
            _dragStart = p;
            _dragging = false;
            HomePage.CaptureMouse();
        };
        HomePage.PreviewMouseMove += (_, e) =>
        {
            if (_dragTile is null)
            {
                return;
            }
            var p = e.GetPosition(HomeEditLayer);
            var d = p - _dragStart;
            if (!_dragging && Math.Abs(d.X) + Math.Abs(d.Y) < 5)
            {
                return;
            }
            if (!_dragging)
            {
                _dragging = true;
                Panel.SetZIndex(_dragTile, 20); // Above the other widgets and the edit layer.
                _dragTile.RenderTransformOrigin = new Point(0.5, 0.5);
            }
            // Lifted: a little larger, following the pointer.
            _dragTile.RenderTransform = new TransformGroup { Children = { new ScaleTransform(1.04, 1.04), new TranslateTransform(d.X, d.Y) } };
            int slot = SlotAt(p);
            PreviewSwap(slot);
            ShowDropMark(slot);
        };
        HomePage.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_dragTile is null)
            {
                return;
            }
            e.Handled = true;
            int from = _dragFrom;
            int to = _dragging ? SlotAt(e.GetPosition(HomeEditLayer)) : -1;
            EndDrag();
            if (to >= 0 && to != from)
            {
                _widgets = HomeWidgets.Move(_widgets, from, to);
                PublishWidgets();
            }
        };
        HomePage.LostMouseCapture += (_, _) => EndDrag();
    }

    void EndDrag()
    {
        if (_dragTile is not { } tile)
        {
            return;
        }
        _dragTile = null; // First: releasing the capture below raises LostMouseCapture again.
        _dragging = false;
        tile.RenderTransform = Transform.Identity;
        Panel.SetZIndex(tile, 0);
        PreviewSwap(-1);
        if (_dropMark is not null)
        {
            _dropMark.Visibility = Visibility.Collapsed;
        }
        if (HomePage.IsMouseCaptured)
        {
            HomePage.ReleaseMouseCapture();
        }
    }

    /// <summary>Shows the widget at <paramref name="slot"/> in the dragged widget's old place (-1: puts it back).</summary>
    void PreviewSwap(int slot)
    {
        if (slot == _previewSlot)
        {
            return;
        }
        if (_previewTile is { } back)
        {
            Grid.SetRow(back, _previewSlot / 3);
            Grid.SetColumn(back, _previewSlot % 3);
            _previewTile = null;
        }
        _previewSlot = slot;
        if (_dragTile is not null && slot >= 0 && slot != _dragFrom && slot < _widgets.Count
            && _widgets[slot] != HomeWidgets.Empty && _homeTiles.TryGetValue(_widgets[slot], out var other))
        {
            Grid.SetRow(other, _dragFrom / 3);
            Grid.SetColumn(other, _dragFrom % 3);
            _previewTile = other;
        }
    }

    /// <summary>The place (0-5) under a point of the edit layer, or -1 outside the grid.</summary>
    int SlotAt(Point p)
    {
        double w = HomeEditLayer.ActualWidth, h = HomeEditLayer.ActualHeight;
        if (w <= 0 || h <= 0 || p.X < 0 || p.Y < 0 || p.X >= w || p.Y >= h)
        {
            return -1;
        }
        int col = Math.Min(2, (int)(p.X / (w / 3)));
        int row = Math.Min(1, (int)(p.Y / (h / 2)));
        return row * 3 + col;
    }

    void ShowDropMark(int slot)
    {
        if (_dropMark is null)
        {
            _dropMark = new Rectangle { RadiusX = 22, RadiusY = 22, StrokeThickness = 2, StrokeDashArray = [4, 3], Margin = new Thickness(6), IsHitTestVisible = false };
        }
        if (!HomeEditLayer.Children.Contains(_dropMark))
        {
            HomeEditLayer.Children.Add(_dropMark); // RenderEditLayer clears the layer.
        }
        _dropMark.Stroke = _text;
        _dropMark.Opacity = 0.55;
        _dropMark.Visibility = slot >= 0 && slot != _dragFrom ? Visibility.Visible : Visibility.Collapsed;
        if (slot >= 0)
        {
            Grid.SetRow(_dropMark, slot / 3);
            Grid.SetColumn(_dropMark, slot % 3);
        }
    }

    /// <summary>Whether a click is on a remove badge or + button of the edit layer.</summary>
    bool OnEditButton(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != HomePage; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
        {
            if (d is Button b && HomeEditLayer.Children.Contains(b))
            {
                return true;
            }
        }
        return false;
    }
}
