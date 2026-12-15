using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using IslandX.Core;

namespace IslandX.Linux;

/// <summary>
/// The island: hangs from the top of the screen (below GNOME's top bar), shows the time, and opens on
/// hover or click. The window keeps one size, bigger than the open island; only the pill inside it grows.
/// </summary>
sealed class IslandWindow : Window
{
    /// <summary>
    /// See-through room around the open island that notices the mouse leaving (see <see cref="TakeMouse"/>).
    /// Wide, so a quick flick doesn't jump over it between two mouse events.
    /// </summary>
    const int CatchMargin = 200;

    readonly IslandSettings _s = new();
    readonly Spring _w, _h, _r, _open;
    readonly Border _pill;
    readonly TextBlock _smallTime = new(), _greeting = new(), _bigTime = new(), _date = new();
    readonly Control _small, _big;
    readonly X11Shape _shape = new();
    readonly DispatcherTimer _hoverTimer, _leaveTimer, _clock;
    bool _isOpen, _pinned, _animating, _mouseOver;
    TimeSpan? _lastFrame;

    public IslandWindow()
    {
        var t = _s.Theme;
        double speed = _s.AnimationSpeed;
        // As the Windows island's springs.
        _w = new Spring { Response = 0.46 / speed, Damping = 1 - 0.45 * _s.Bounce / 100.0 };
        _h = new Spring { Response = _w.Response, Damping = _w.Damping };
        _r = new Spring { Response = 0.40 / speed, Damping = 1 };
        _open = new Spring { Response = 0.30 / speed, Damping = 1, Epsilon = 0.004 };

        Title = "IslandX";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Width = t.ExpandedWidth + 2 * CatchMargin;
        Height = t.ExpandedHeight + CatchMargin;
        // A dock, like a panel: GNOME keeps it above normal windows, on every workspace, out of Alt+Tab,
        // and below fullscreen apps. Not Topmost as well: that would put it above fullscreen apps too.
        X11Properties.SetNetWmWindowType(this, X11NetWmWindowType.Dock);

        var text = Brush(t.TextColor);
        _smallTime.Foreground = _bigTime.Foreground = text;
        _smallTime.FontSize = 13;
        _smallTime.FontWeight = _bigTime.FontWeight = FontWeight.SemiBold;
        _greeting.Foreground = Brush(t.AccentColor);
        _greeting.FontSize = _date.FontSize = 13;
        _bigTime.FontSize = 40;
        _date.Foreground = Brush(t.SecondaryTextColor);
        _smallTime.HorizontalAlignment = HorizontalAlignment.Center;
        _smallTime.VerticalAlignment = VerticalAlignment.Center;
        _small = _smallTime;
        _big = new StackPanel
        {
            Width = t.ExpandedWidth - 2 * t.Padding,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _greeting, _bigTime, _date },
        };
        _pill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft,
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new(Color.Parse(t.BackgroundColor), 0), new(Color.Parse(t.GradientColor), 1) },
            },
            BoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetY = 4,
                Blur = t.ShadowBlur,
                Color = Color.FromArgb((byte)(t.ShadowOpacity * 255 / 100), 0, 0, 0),
            }),
            Child = new Panel { Children = { _small, _big } },
        };
        Content = new Panel { Background = Brushes.Transparent, Children = { _pill } }; // Transparent, not null: it takes the mouse.

        var quit = new MenuItem { Header = "Quit IslandX" };
        quit.Click += (_, _) => Close();
        _pill.ContextMenu = new ContextMenu { Items = { quit } };

        _hoverTimer = Once(_s.HoverDelayMs, () => SetOpen(true));
        _leaveTimer = Once(_s.CollapseDelayMs, () => SetOpen(false));
        _clock = Once(1000, UpdateClock);
        _pill.PointerEntered += (_, _) =>
        {
            _mouseOver = true;
            TakeMouse();
            _leaveTimer.Stop();
            if (!_isOpen)
            {
                _hoverTimer.Start();
            }
        };
        _pill.PointerExited += (_, _) =>
        {
            _mouseOver = false;
            TakeMouse();
            _hoverTimer.Stop();
            if (_isOpen && !_pinned)
            {
                _leaveTimer.Start();
            }
        };
        _pill.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_pill).Properties.IsLeftButtonPressed)
            {
                _hoverTimer.Stop();
                _pinned = !_pinned; // The first click keeps it open, the next one closes it.
                SetOpen(_pinned);
            }
        };

        SetTargets();
        foreach (var s in new[] { _w, _h, _r, _open })
        {
            s.Snap(s.Target);
        }
        DrawFrame();
        UpdateClock();
        Opened += (_, _) =>
        {
            Place();
            TakeMouse();
            Screens.Changed += (_, _) => Place();
            DispatcherTimer.RunOnce(Report, TimeSpan.FromSeconds(1));
        };
        Closed += (_, _) => _shape.Dispose();
    }

    /// <summary>Top centre of the main screen, below the desktop's own bar.</summary>
    void Place()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen)
        {
            return;
        }
        int width = (int)Math.Round(Width * screen.Scaling);
        Position = new PixelPoint(screen.Bounds.X + (screen.Bounds.Width - width) / 2, screen.WorkingArea.Y);
    }

    /// <summary>One line for whoever tests this from a terminal: where the desktop really put the window.</summary>
    void Report()
    {
        var screen = Screens.Primary;
        Console.WriteLine($"IslandX: desktop {Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "?"}"
            + $" ({Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "?"}), screen {screen?.Bounds}, work area {screen?.WorkingArea},"
            + $" scale {screen?.Scaling}, window at {Position}, see-through: {ActualTransparencyLevel}");
    }

    void SetOpen(bool open)
    {
        if (open == _isOpen)
        {
            return;
        }
        _isOpen = open;
        _pinned &= open;
        UpdateClock();
        SetTargets();
        TakeMouse();
        if (!_animating)
        {
            _animating = true;
            _lastFrame = null;
            RequestAnimationFrame(OnFrame);
        }
    }

    void SetTargets()
    {
        var t = _s.Theme;
        _w.Target = _isOpen ? t.ExpandedWidth : t.CompactWidth;
        _h.Target = _isOpen ? t.ExpandedHeight : t.CompactHeight;
        _r.Target = _isOpen ? t.ExpandedCornerRadius : Math.Min(t.CompactCornerRadius, t.CompactHeight / 2.0);
        _open.Target = _isOpen ? 1 : 0;
    }

    void OnFrame(TimeSpan now)
    {
        double dt = _lastFrame is { } last ? (now - last).TotalSeconds : 1 / 60.0;
        _lastFrame = now;
        _animating = Spring.Advance(dt, _w, _h, _r, _open);
        DrawFrame();
        if (_animating)
        {
            RequestAnimationFrame(OnFrame);
        }
    }

    void DrawFrame()
    {
        _pill.Width = _w.Value;
        _pill.Height = _h.Value;
        _pill.CornerRadius = new CornerRadius(0, 0, _r.Value, _r.Value); // Grows out of the top edge.
        _small.Opacity = Math.Clamp(1 - 2 * _open.Value, 0, 1);
        _big.Opacity = Math.Clamp(2 * _open.Value - 1, 0, 1);
    }

    /// <summary>
    /// The mouse reaches the pill only; clicks next to it go to the window below. While the mouse is on the
    /// pill the whole window listens instead: XWayland doesn't tell an X11 window that the mouse left it for
    /// a Wayland one, so the first move off the pill must land on this window to be noticed.
    /// </summary>
    void TakeMouse()
    {
        if (TryGetPlatformHandle() is not { } handle)
        {
            return;
        }
        double k = RenderScaling;
        double w = _mouseOver ? Width : _w.Target, h = _mouseOver ? Height : _h.Target;
        _shape.SetInput(handle.Handle, (int)((Width - w) / 2 * k), 0, (int)Math.Ceiling(w * k), (int)Math.Ceiling(h * k));
    }

    void UpdateClock()
    {
        var now = DateTime.Now;
        _smallTime.Text = _bigTime.Text = Clock.Time(now, _s.ClockFormat, CultureInfo.CurrentCulture);
        _greeting.Text = IslandText.Greeting(now.Hour, _s.GreetingName);
        _date.Text = now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        _clock.Interval = TimeSpan.FromMilliseconds(60_000 - now.Second * 1000 - now.Millisecond + 20); // Once a minute, right on it.
        _clock.Start();
    }

    static DispatcherTimer Once(int milliseconds, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds)) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        return timer;
    }

    static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
