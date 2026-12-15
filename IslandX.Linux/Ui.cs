using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux;

/// <summary>A theme's brushes, and the small controls the island and dashboard are made of. A new theme makes a new one.</summary>
sealed class Ui(IslandTheme theme)
{
    public IslandTheme Theme { get; } = theme;
    public IBrush Text { get; } = Brush(theme.TextColor);
    public IBrush Secondary { get; } = Brush(theme.SecondaryTextColor);
    public IBrush Accent { get; } = Brush(theme.AccentColor);
    public IBrush Back { get; } = Brush(Color.Parse(theme.BackgroundColor) is var b ? Color.FromRgb(b.R, b.G, b.B) : default);
    public IBrush Tile { get; } = Faint(theme, 0.07);
    public IBrush Hover { get; } = Faint(theme, 0.16);

    static SolidColorBrush Faint(IslandTheme t, double opacity) => new(Color.Parse(t.TextColor), opacity);
    static SolidColorBrush Brush(Color c) => new(c);
    public static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    /// <summary>The song's colour made readable on this theme, or the accent.</summary>
    public IBrush SongColor(string? artHex) => artHex is null ? Accent : Brush(ArtColor.Readable(artHex, Theme.BackgroundColor));

    public TextBlock Label(double size, IBrush brush, FontWeight weight = FontWeight.Normal) => new()
    {
        FontSize = size,
        Foreground = brush,
        FontWeight = weight,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public Border Card(Control child) => new() { Background = Tile, CornerRadius = new CornerRadius(18), Padding = new Thickness(16), Child = child };

    public static Avalonia.Controls.Shapes.Path Icon(string data, IBrush brush, double size) => new()
    {
        Data = Geometry.Parse(data),
        Fill = brush,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A round icon button; a filled one is the page's main action.</summary>
    public Button IconButton(string icon, string name, Action click, double size = 34, bool filled = false)
    {
        var b = Plain(Icon(icon, filled ? Back : Text, size * 0.42), name, click, filled);
        b.Width = b.Height = size;
        b.CornerRadius = new CornerRadius(size / 2);
        ToolTip.SetTip(b, name);
        return b;
    }

    public Button TextButton(string text, Action click, bool filled = false)
    {
        var label = Label(13, filled ? Back : Text, FontWeight.Medium);
        label.Text = text;
        var b = Plain(label, text, click, filled);
        b.Height = 32;
        b.Padding = new Thickness(14, 0);
        b.CornerRadius = new CornerRadius(16);
        return b;
    }

    Button Plain(object content, string name, Action click, bool filled)
    {
        var b = new Button
        {
            Content = content,
            Background = filled ? Text : Tile,
            BorderThickness = default,
            Padding = default,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        // Fluent's own hover colours don't know the theme.
        foreach (string state in new[] { "PointerOver", "Pressed", "Disabled" })
        {
            b.Resources["ButtonBackground" + state] = filled ? Text : state == "Disabled" ? Tile : Hover;
        }
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Puts another icon in an <see cref="IconButton"/> (play becomes pause).</summary>
    public static void SetIcon(Button b, string icon, string name)
    {
        if (b.Content is Avalonia.Controls.Shapes.Path p && !Equals(p.Tag, icon))
        {
            p.Tag = icon;
            p.Data = Geometry.Parse(icon);
            AutomationProperties.SetName(b, name);
            ToolTip.SetTip(b, name);
        }
    }
}

/// <summary>Icons as shapes on a 24 x 24 grid: Ubuntu has no icon font they could come from.</summary>
static class Icons
{
    public const string Play = "M8,5 L19,12 L8,19 Z";
    public const string Pause = "M7,5 H10.5 V19 H7 Z M13.5,5 H17 V19 H13.5 Z";
    public const string Next = "M6,5 L15,12 L6,19 Z M16,5 H18.5 V19 H16 Z";
    public const string Previous = "M18,5 L9,12 L18,19 Z M5.5,5 H8 V19 H5.5 Z";
    public const string Note = "M12,3 V13.6 A4,4 0 1 0 14,17 V7 H18 V3 Z";
    public const string Speaker = "M4,9 V15 H8 L13,20 V4 L8,9 Z M15.5,8 A5,5 0 0 1 15.5,16 Z";
    public const string Muted = "M4,9 V15 H8 L13,20 V4 L8,9 Z M15.6,9.6 L17,8.2 L19.4,10.6 L21.8,8.2 L23.2,9.6 L20.8,12 L23.2,14.4 L21.8,15.8 L19.4,13.4 L17,15.8 L15.6,14.4 L18,12 Z";
    public const string Bolt = "M13,3 L5,13 H11 L10,21 L19,10 H13 Z";
    public const string Battery = "M3,8 H19 V16 H3 Z M20,10.5 H22 V13.5 H20 Z";
    public const string Sliders = "M4,6 H13 V8 H4 Z M17,6 H20 V8 H17 Z M14,4 H16 V10 H14 Z M4,16 H7 V18 H4 Z M11,16 H20 V18 H11 Z M8,14 H10 V20 H8 Z";
    public const string Close = "M6.4,5 L12,10.6 L17.6,5 L19,6.4 L13.4,12 L19,17.6 L17.6,19 L12,13.4 L6.4,19 L5,17.6 L10.6,12 L5,6.4 Z";
    public const string Plus = "M11,5 H13 V11 H19 V13 H13 V19 H11 V13 H5 V11 H11 Z";
    public const string Trash = "M6,8.5 H18 L17,20 H7 Z M5,5 H9.5 L10.5,4 H13.5 L14.5,5 H19 V7 H5 Z";
    public const string Timer = "M9,2 H15 V4 H9 Z M12,5 A8.5,8.5 0 1 0 12.01,5 Z M11,8.5 H13 V14.5 H11 Z";
    public const string Reset = "M12,5 V1.5 L7,6 L12,10.5 V7 A5.5,5.5 0 1 1 6.5,12.5 H4.5 A7.5,7.5 0 1 0 12,5 Z";
}

/// <summary>A thin bar that shows a level and takes it: drag, click, or the arrow keys.</summary>
sealed class LevelBar : Control
{
    double _value;
    bool _dragging;

    public IBrush Fill { get; set; } = Brushes.White;
    public IBrush Track { get; set; } = Brushes.Gray;

    /// <summary>Asks only when the mouse is let go (seeking in a song); otherwise also while dragging (volume).</summary>
    public bool OnRelease { get; init; }

    public event Action<double>? Picked;

    public LevelBar()
    {
        Height = 18;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public double Value
    {
        get => _value;
        set
        {
            double v = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
            if (!_dragging && Math.Abs(v - _value) > 0.0005)
            {
                _value = v;
                InvalidateVisual();
            }
        }
    }

    public override void Render(DrawingContext c)
    {
        double w = Bounds.Width, y = Bounds.Height / 2, h = IsFocused ? 7 : 5;
        c.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // The whole height takes the mouse.
        c.DrawRectangle(Track, null, new Rect(0, y - h / 2, w, h), h / 2, h / 2);
        if (_value > 0)
        {
            c.DrawRectangle(Fill, null, new Rect(0, y - h / 2, Math.Max(h, w * _value), h), h / 2, h / 2);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (IsEnabled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _dragging = true;
            e.Pointer.Capture(this);
            Drag(e, done: false);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragging)
        {
            Drag(e, done: false);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_dragging)
        {
            Drag(e, done: true);
            _dragging = false;
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _dragging = false;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = e.Key switch { Key.Right or Key.Up => 0.05, Key.Left or Key.Down => -0.05, _ => 0 };
        if (step != 0 && IsEnabled)
        {
            Value = _value + step;
            Picked?.Invoke(_value);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostFocus(FocusChangedEventArgs e) => InvalidateVisual();

    void Drag(PointerEventArgs e, bool done)
    {
        double v = Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1);
        bool moved = v != _value;
        _value = v;
        InvalidateVisual();
        if (OnRelease ? done : moved)
        {
            Picked?.Invoke(v);
        }
    }
}
