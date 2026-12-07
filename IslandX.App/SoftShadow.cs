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
/// </summary>
sealed class SoftShadow
{
    readonly Canvas _host;
    readonly Grid _slices = new() { IsHitTestVisible = false };
    double _margin, _depth;

    /// <param name="host">A zero-size Canvas at the shape's top-left corner.</param>
    public SoftShadow(Canvas host)
    {
        _host = host;
        for (int i = 0; i < 3; i++)
        {
            _slices.ColumnDefinitions.Add(new ColumnDefinition());
            _slices.RowDefinitions.Add(new RowDefinition());
        }
        _host.Children.Add(_slices);
    }

    /// <summary>Draws the shadow image; null color hides it. Radius is the shape's corner radius at rest.</summary>
    public void Build(Color? color, double blur, double depth, double radius)
    {
        _slices.Children.Clear();
        _host.Visibility = color is null ? Visibility.Collapsed : Visibility.Visible;
        if (color is not { } c)
        {
            return;
        }
        _depth = depth;
        _margin = Math.Ceiling(blur + 2);
        double corner = _margin + Math.Ceiling(radius); // Each corner slice holds the blur and the rounding.
        double inner = 2 * Math.Ceiling(radius) + 8;          // A small straight middle to stretch.
        int size = (int)(2 * _margin + inner);

        // The shape, blurred; the shape itself is cut out so a see-through island isn't darkened.
        var shape = new Border { Width = inner, Height = inner, CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(c) };
        if (blur > 0)
        {
            shape.Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian };
        }
        var cut = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, size, size)),
            new RectangleGeometry(new Rect(_margin, _margin - depth, inner, inner), radius, radius));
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
        for (int row = 0; row < 3; row++)
        {
            for (int col = 0; col < 3; col++)
            {
                if (row == 1 && col == 1)
                {
                    continue; // The middle is under the island.
                }
                var image = new Image { Source = new CroppedBitmap(bitmap, new Int32Rect(at[col], at[row], span[col], span[row])), Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality);
                Grid.SetRow(image, row);
                Grid.SetColumn(image, col);
                _slices.Children.Add(image);
            }
        }
        _slices.ColumnDefinitions[0].Width = _slices.ColumnDefinitions[2].Width = new GridLength(corner);
        _slices.RowDefinitions[0].Height = _slices.RowDefinitions[2].Height = new GridLength(corner);
        _slices.ColumnDefinitions[1].Width = _slices.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
    }

    /// <summary>Fits the shadow to the shape's current size: two values per frame, no blurring.</summary>
    public void Fit(double width, double height)
    {
        if (_host.Visibility != Visibility.Visible)
        {
            return;
        }
        _slices.Width = width + 2 * _margin;
        _slices.Height = height + 2 * _margin;
        Canvas.SetLeft(_slices, -_margin);
        Canvas.SetTop(_slices, -_margin + _depth);
    }
}
