using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace IslandX.App;

/// <summary>
/// A soft shadow (or glow) around a rounded rectangle, blurred once into a small bitmap and
/// stretched as 9 slices. A live DropShadowEffect re-blurred the whole island on every animation
/// frame in software rendering: measured, it was more than half of the animation's CPU.
/// The bitmap must match the shape's corner radius, or a sliver between the rounded shape and
/// the cut-out stays empty (a visible gap at the corners of the open island). So one bitmap is
/// made per radius (in 2 px steps) the first time it is needed, and kept.
/// </summary>
sealed class SoftShadow
{
    const int RadiusStep = 2;

    readonly Canvas _host;
    readonly Grid _slices = new() { IsHitTestVisible = false };
    readonly Image[] _images = new Image[8];
    readonly Dictionary<int, (CroppedBitmap[] Parts, double Corner)> _byRadius = [];
    Color? _color;
    double _blur, _margin, _depth;
    int _radius = -1;

    /// <param name="host">A zero-size Canvas at the shape's top-left corner.</param>
    public SoftShadow(Canvas host)
    {
        _host = host;
        for (int i = 0; i < 3; i++)
        {
            _slices.ColumnDefinitions.Add(new ColumnDefinition());
            _slices.RowDefinitions.Add(new RowDefinition());
        }
        int n = 0;
        for (int row = 0; row < 3; row++)
        {
            for (int col = 0; col < 3; col++)
            {
                if (row == 1 && col == 1)
                {
                    continue; // The middle is under the island.
                }
                var image = new Image { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality);
                Grid.SetRow(image, row);
                Grid.SetColumn(image, col);
                _images[n++] = image;
                _slices.Children.Add(image);
            }
        }
        _slices.ColumnDefinitions[1].Width = _slices.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
        _host.Children.Add(_slices);
    }

    /// <summary>Sets the color (null hides it), blur and drop. Radius is the shape's corner radius at rest.</summary>
    public void Build(Color? color, double blur, double depth, double radius)
    {
        _byRadius.Clear();
        _radius = -1;
        _color = color;
        _host.Visibility = color is null ? Visibility.Collapsed : Visibility.Visible;
        if (color is null)
        {
            return;
        }
        _blur = blur;
        _depth = depth;
        _margin = Math.Ceiling(blur + 2);
        UseRadius(radius);
    }

    /// <summary>Fits the shadow to the shape's current size and rounding: a few values per frame, a new blur only for a radius not seen before.</summary>
    public void Fit(double width, double height, double radius)
    {
        if (_host.Visibility != Visibility.Visible)
        {
            return;
        }
        UseRadius(radius);
        _slices.Width = width + 2 * _margin;
        _slices.Height = height + 2 * _margin;
        Canvas.SetLeft(_slices, -_margin);
        Canvas.SetTop(_slices, -_margin + _depth);
    }

    void UseRadius(double radius)
    {
        // Round up: a cut-out a little rounder than the shape hides under it; a sharper one leaves a gap.
        int r = (int)Math.Ceiling(Math.Max(0, radius) / RadiusStep) * RadiusStep;
        if (r == _radius || _color is not { } c)
        {
            return;
        }
        _radius = r;
        if (!_byRadius.TryGetValue(r, out var made))
        {
            made = Make(c, r);
            _byRadius[r] = made;
        }
        for (int i = 0; i < 8; i++)
        {
            _images[i].Source = made.Parts[i];
        }
        _slices.ColumnDefinitions[0].Width = _slices.ColumnDefinitions[2].Width = new GridLength(made.Corner);
        _slices.RowDefinitions[0].Height = _slices.RowDefinitions[2].Height = new GridLength(made.Corner);
    }

    (CroppedBitmap[] Parts, double Corner) Make(Color c, int radius)
    {
        double corner = _margin + radius;     // Each corner slice holds the blur and the rounding.
        double inner = 2 * radius + 8;        // A small straight middle to stretch.
        int size = (int)(2 * _margin + inner);

        // The shape, blurred; the shape itself is cut out so a see-through island isn't darkened.
        var shape = new Border { Width = inner, Height = inner, CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(c) };
        if (_blur > 0)
        {
            shape.Effect = new BlurEffect { Radius = _blur, KernelType = KernelType.Gaussian };
        }
        var cut = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, size, size)),
            new RectangleGeometry(new Rect(_margin, _margin - _depth, inner, inner), radius, radius));
        var canvas = new Grid { Width = size, Height = size, Clip = cut };
        shape.Margin = new Thickness(_margin, _margin, _margin, _margin);
        canvas.Children.Add(shape);
        canvas.Measure(new Size(size, size));
        canvas.Arrange(new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(canvas);
        bitmap.Freeze();

        int[] at = [0, (int)corner, size - (int)corner];
        int[] span = [(int)corner, size - 2 * (int)corner, (int)corner];
        var parts = new CroppedBitmap[8];
        int n = 0;
        for (int row = 0; row < 3; row++)
        {
            for (int col = 0; col < 3; col++)
            {
                if (row == 1 && col == 1)
                {
                    continue;
                }
                var part = new CroppedBitmap(bitmap, new Int32Rect(at[col], at[row], span[col], span[row]));
                part.Freeze();
                parts[n++] = part;
            }
        }
        return (parts, corner);
    }
}
