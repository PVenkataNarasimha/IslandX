using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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
        MaxWidth = size, // Not Width and Height: a narrow shape would sit at the left of that square.
        MaxHeight = size,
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

    /// <summary>A pill with a word on it. A small one is for rows of choices.</summary>
    public Button TextButton(string text, Action click, bool filled = false, bool small = false)
    {
        var label = Label(small ? 12 : 13, filled ? Back : Text, FontWeight.Medium);
        label.Text = text;
        var b = Plain(label, text, click, filled);
        b.Height = small ? 28 : 32;
        b.Padding = new Thickness(small ? 10 : 14, 0);
        b.CornerRadius = new CornerRadius(16);
        return b;
    }

    /// <summary>What a page shows while its feature is off: what it does, and a button that turns it on.</summary>
    public Border Off(string text, string button, Action click)
    {
        var label = Label(14, Secondary);
        label.Text = text;
        label.TextWrapping = TextWrapping.WrapWithOverflow;
        label.TextAlignment = TextAlignment.Center;
        label.MaxWidth = 460;
        var on = TextButton(button, click, filled: true);
        on.HorizontalAlignment = HorizontalAlignment.Center;
        return Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 16, Children = { label, on } });
    }

    /// <summary>Shows a <see cref="TextButton"/> as the chosen one of its row, or not.</summary>
    public void Mark(Button b, bool on)
    {
        Fill(b, on);
        ((TextBlock)b.Content!).Foreground = on ? Back : Text;
    }

    /// <summary>A button's background: full of colour when it is on.</summary>
    public void Fill(Button b, bool on)
    {
        b.Background = on ? Text : Tile;
        foreach (string state in new[] { "PointerOver", "Pressed" })
        {
            b.Resources["ButtonBackground" + state] = on ? Text : Hover;
        }
    }

    /// <summary>A text box in the theme's colours. Without a background it is the paper of a note.</summary>
    public TextBox Input(string name, string hint, IBrush? background = null)
    {
        var box = new TextBox
        {
            PlaceholderText = hint,
            Foreground = Text,
            PlaceholderForeground = Text, // The box draws it half see-through.
            CaretBrush = Text,
            FontSize = 14,
            CornerRadius = new CornerRadius(12),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        background ??= Brushes.Transparent;
        box.Background = background;
        box.BorderThickness = default;
        foreach (string state in new[] { "PointerOver", "Focused" })
        {
            box.Resources["TextControlBackground" + state] = background;
            box.Resources["TextControlForeground" + state] = Text;
            box.Resources["TextControlPlaceholderForeground" + state] = Text;
            box.Resources["TextControlBorderThemeThickness" + state] = default(Thickness);
            box.Resources["TextControlBorderBrush" + state] = Brushes.Transparent;
        }
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>A button around anything, in the theme's colours.</summary>
    public Button Plain(object content, string name, Action click, bool filled = false)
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

    /// <summary>The keyboard goes to a box on a page that is only just being shown: it can take it after the layout.</summary>
    public static void FocusSoon(Control box) => Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Loaded);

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
    public const string Minus = "M5,11 H19 V13 H5 Z";
    public const string Back = "M15.5,4.5 L17,6 L11,12 L17,18 L15.5,19.5 L8,12 Z";
    public const string Forward = "M8.5,4.5 L7,6 L13,12 L7,18 L8.5,19.5 L16,12 Z";
    public const string Bell = "M12,3 A6,6 0 0 0 6,9 V14 L4,17 H20 L18,14 V9 A6,6 0 0 0 12,3 Z M10,18.5 H14 A2,2 0 0 1 10,18.5 Z";
    public const string Glass = "M5,4 H19 L17.2,20.5 H6.8 Z";
    public const string Eye = "M12,6 C7,6 3,9.5 1.5,12 C3,14.5 7,18 12,18 C17,18 21,14.5 22.5,12 C21,9.5 17,6 12,6 Z M12,8.5 A3.5,3.5 0 1 1 11.99,8.5 Z";
    public const string Person = "M12,2.5 A2,2 0 1 0 12.01,2.5 Z M4,4 L6,3.5 L9,8 H15 L18,3.5 L20,4 L16,10.5 V21.5 H13.2 V15 H10.8 V21.5 H8 V10.5 Z";
    public const string Moon = "M20,14.5 A8.5,8.5 0 1 1 9.5,4 A7,7 0 0 0 20,14.5 Z";
    public const string Sun = "M12,7.5 A4.5,4.5 0 1 0 12.01,7.5 Z M11,1.5 H13 V5 H11 Z M11,19 H13 V22.5 H11 Z M1.5,11 H5 V13 H1.5 Z M19,11 H22.5 V13 H19 Z"
        + " M4.6,3.2 L7.1,5.7 L5.7,7.1 L3.2,4.6 Z M18.3,16.9 L20.8,19.4 L19.4,20.8 L16.9,18.3 Z M19.4,3.2 L20.8,4.6 L18.3,7.1 L16.9,5.7 Z M5.7,16.9 L7.1,18.3 L4.6,20.8 L3.2,19.4 Z";
    public const string Cloud = "M7,19 A4.5,4.5 0 0 1 6.5,10.1 A6,6 0 0 1 18,9.5 A4.8,4.8 0 0 1 17.5,19 Z";
    public const string SunCloud = "M7,20 A4,4 0 0 1 6.5,12.1 A5.2,5.2 0 0 1 16.5,11.6 A4.3,4.3 0 0 1 16.2,20 Z M13.2,6.4 A4.2,4.2 0 1 1 20.2,11 A6,6 0 0 0 17.9,10 A7,7 0 0 0 13.2,6.4 Z";
    const string HighCloud = "M7,15 A4.5,4.5 0 0 1 6.5,6.1 A6,6 0 0 1 18,5.5 A4.8,4.8 0 0 1 17.5,15 Z ";
    public const string Rain = HighCloud + "M8,17 H9.6 L8.4,21 H6.8 Z M12,17 H13.6 L12.4,21 H10.8 Z M16,17 H17.6 L16.4,21 H14.8 Z";
    public const string Snow = HighCloud + "M8,17 A1.3,1.3 0 1 0 8.01,17 Z M12,19 A1.3,1.3 0 1 0 12.01,19 Z M16,17 A1.3,1.3 0 1 0 16.01,17 Z";
    public const string Storm = HighCloud + "M11.5,16.5 L9,20 H11.3 L10.5,23.5 L14.5,18.8 H12.2 L13.3,16.5 Z";
    public const string Fog = HighCloud + "M5,17 H19 V18.5 H5 Z M7,20 H17 V21.5 H7 Z";
    public const string Wifi = "M1.4,8.4 A15,15 0 0 1 22.6,8.4 L20.9,10.1 A12.6,12.6 0 0 0 3.1,10.1 Z M5.2,12.2 A9.6,9.6 0 0 1 18.8,12.2 L17.1,13.9 A7.2,7.2 0 0 0 6.9,13.9 Z M9,16 A4.2,4.2 0 0 1 15,16 L12,19 Z";
    public const string Bluetooth = "M11,2 H12.2 L18,7.8 L13.8,12 L18,16.2 L12.2,22 H11 V14.8 L6.4,19.4 L5,18 L11,12 L5,6 L6.4,4.6 L11,9.2 Z M13,5.6 V9.9 L15.2,7.8 Z M13,14.1 V18.4 L15.2,16.2 Z";
    public const string Plane = "M21,15.5 V13.5 L13.5,8.8 V4 A1.5,1.5 0 0 0 10.5,4 V8.8 L3,13.5 V15.5 L10.5,13.2 V18 L8.5,19.6 V21 L12,20 L15.5,21 V19.6 L13.5,18 V13.2 Z";
    public const string Microphone = "M12,2.5 A3,3 0 0 0 9,5.5 V11.5 A3,3 0 0 0 15,11.5 V5.5 A3,3 0 0 0 12,2.5 Z M5.5,11 H7.3 A4.7,4.7 0 0 0 16.7,11 H18.5 A6.5,6.5 0 0 1 13,17.4 V21 H11 V17.4 A6.5,6.5 0 0 1 5.5,11 Z";
    public const string MicrophoneOff = Microphone + " M4.2,3 L21,19.8 L19.8,21 L3,4.2 Z";
    public const string Camera = "M2.5,7 H15.5 V17 H2.5 Z M16.5,10.5 L21.5,7.5 V16.5 L16.5,13.5 Z";
    public const string Download = "M11,3 H13 V11.5 H17 L12,17 L7,11.5 H11 Z M5,19 H19 V21 H5 Z";
    public const string Picture = "M3,5 H21 V19 H3 Z M5,17 H19 L14.5,10.5 L11,15 L8.8,12.6 Z M8,7.4 A1.6,1.6 0 1 0 8.01,7.4 Z";
    public const string Warning = "M12,3 L22.5,21 H1.5 Z M11,9.5 H13 V15.5 H11 Z M11,17 H13 V19 H11 Z";
    public const string Home = "M12,3 L22,11.5 H19 V20.5 H14 V14.5 H10 V20.5 H5 V11.5 H2 Z";
    public const string Toggle = "M7,6 H17 A6,6 0 0 1 17,18 H7 A6,6 0 0 1 7,6 Z M17,8.2 A3.8,3.8 0 1 0 17.01,8.2 Z";
    public const string Pencil = "M4,16.5 L15,5.5 L18.5,9 L7.5,20 H4 Z M16.2,4.3 L17.8,2.7 L21.3,6.2 L19.7,7.8 Z";
    public const string Calendar = "M4,5 H7 V3 H9 V5 H15 V3 H17 V5 H20 V21 H4 Z M6,10 V19 H18 V10 Z M8,12 H11.5 V15.5 H8 Z";
    public const string Clipboard = "M9,2.5 H15 V4 H19 V21.5 H5 V4 H9 Z M8,9 H16 V10.6 H8 Z M8,12.5 H16 V14.1 H8 Z M8,16 H13 V17.6 H8 Z";
    public const string Swap = "M7,4 L11,8.5 H8 V14 H6 V8.5 H3 Z M17,20 L13,15.5 H16 V10 H18 V15.5 H21 Z";
    public const string Chart = "M4,13 H8 V20 H4 Z M10,8 H14 V20 H10 Z M16,4 H20 V20 H16 Z";
    public const string Lines = "M4,6 H20 V8 H4 Z M4,11 H20 V13 H4 Z M4,16 H14 V18 H4 Z";
    public const string File = "M6,2.5 H14 L19,7.5 V21.5 H6 Z M13.5,4.5 V8.5 H17.5 Z";
    public const string Pin = "M8,3 H16 V5 H15 V11 L18,14 V16 H13 V22 H11 V16 H6 V14 L9,11 V5 H8 Z";
    public const string Search = "M10.5,3 A7.5,7.5 0 1 0 10.51,3 Z M10.5,5.2 A5.3,5.3 0 1 1 10.49,5.2 Z M15.2,16.8 L16.8,15.2 L21.6,20 L20,21.6 Z";
    public const string Apps = "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z";
    public new const string Equals = "M4,8 H20 V10.5 H4 Z M4,13.5 H20 V16 H4 Z";
    public const string Phone = "M8,2 H16 A2,2 0 0 1 18,4 V20 A2,2 0 0 1 16,22 H8 A2,2 0 0 1 6,20 V4 A2,2 0 0 1 8,2 Z M8,4.5 V17.5 H16 V4.5 Z M10.5,19 H13.5 V20.4 H10.5 Z";
    public const string Hourglass = "M6,2.5 H18 V4.5 H17 V7 L13.6,12 L17,17 V19.5 H18 V21.5 H6 V19.5 H7 V17 L10.4,12 L7,7 V4.5 H6 Z M9,4.5 V6.4 L12,10.8 L15,6.4 V4.5 Z M12,13.2 L9,17.6 V19.5 H15 V17.6 Z";
    public const string Lock = "M7,10 V7.5 A5,5 0 0 1 17,7.5 V10 H19 V21 H5 V10 Z M9,10 H15 V7.5 A3,3 0 0 0 9,7.5 Z";
    public const string Reset = "M12,5 V1.5 L7,6 L12,10.5 V7 A5.5,5.5 0 1 1 6.5,12.5 H4.5 A7.5,7.5 0 1 0 12,5 Z";
}

/// <summary>An icon, a bar for the level, and the level in words. For sound the icon is a button that mutes.</summary>
sealed class LevelRow : DockPanel
{
    readonly Button? _mute;
    readonly string _icon, _mutedIcon;
    readonly LevelBar _bar;
    readonly TextBlock _text;

    public LevelRow(Ui ui, string icon, string name, Action<int> set, Action? mute = null, string mutedIcon = "")
    {
        (_icon, _mutedIcon) = (icon, mutedIcon);
        _mute = mute is null ? null : ui.IconButton(icon, "Mute", mute, 32);
        Control start = _mute ?? (Control)new Border { Width = 32, Height = 32, Child = Ui.Icon(icon, ui.Text, 15) };
        _bar = new LevelBar { Fill = ui.Text, Track = ui.Hover, Margin = new Thickness(12, 0) };
        _bar.Picked += v => set((int)Math.Round(v * 100));
        AutomationProperties.SetName(_bar, name);
        _text = ui.Label(12, ui.Secondary);
        _text.Width = 38;
        _text.TextAlignment = TextAlignment.Right;
        SetDock(start, Dock.Left);
        SetDock(_text, Dock.Right);
        Children.AddRange([start, _text, _bar]);
    }

    /// <param name="level">In percent; null hides the row: this PC has no such thing.</param>
    public void Show(int? level, bool muted = false)
    {
        IsVisible = level is not null;
        _bar.Value = muted ? 0 : (level ?? 0) / 100.0;
        _text.Text = muted ? "Muted" : $"{level}%";
        if (_mute is not null)
        {
            Ui.SetIcon(_mute, muted ? _mutedIcon : _icon, muted ? "Unmute" : "Mute");
        }
    }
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
