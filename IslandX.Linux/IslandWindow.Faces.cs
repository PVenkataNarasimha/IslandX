using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>How the island looks, opens and closes.</summary>
partial class IslandWindow
{
    /// <summary>
    /// See-through room around the open island that notices the mouse leaving (see <see cref="TakeMouse"/>).
    /// Wide, so a quick flick doesn't jump over it between two mouse events.
    /// </summary>
    const int CatchMargin = 200;

    /// <summary>What the pill shows, each with its own size.</summary>
    enum Face { Compact, Message, Preview, Dashboard }

    sealed class Layer(Control view)
    {
        public readonly Control View = view;
        public readonly Spring Opacity = new() { Damping = 1, Epsilon = 0.004 };
    }

    readonly NativeWindow _native = new();
    readonly bool _desktopAnimates = DesktopSettings.AnimationsEnabled();
    readonly Spring _w = new(), _h = new(), _r = new() { Damping = 1 };
    readonly Border _pill = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
    readonly EdgeLightView _edge = new();

    Ui _ui = null!;
    CompactView _compact = null!;
    MessageView _message = null!;
    Dashboard _dash = null!;
    MusicCard _previewMusic = null!;
    Control _previewClock = null!;
    TextBlock _previewTime = null!, _previewDate = null!, _previewGreeting = null!, _previewBattery = null!;
    Border _gloss = null!;
    Dictionary<Face, Layer> _layers = [];
    Face _face;

    /// <summary>
    /// The memory of the closed dashboard, or of another window that closed, goes back to the system: what they
    /// read isn't needed any more.
    /// </summary>
    readonly DispatcherTimer _tidy = Once(() =>
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Os.GiveMemoryBack();
    });

    bool _animating, _mouseOver;
    TimeSpan? _lastFrame;

    /// <summary>Makes every view for the current theme: at the start, and after a changed setting.</summary>
    void Build()
    {
        var page = DashPage.Home;
        if (_layers.Count > 0)
        {
            page = _dash.Page;
            _dash.ControlsView.Leave();
            _compact.Animate(false); // Its bars would go on moving, unseen.
        }
        var t = _s.Theme;
        _ui = new Ui(t);
        RequestedThemeVariant = t.IsLight() ? ThemeVariant.Light : ThemeVariant.Dark;

        // As the Windows island's springs.
        _w.Response = _h.Response = 0.46 / _s.AnimationSpeed;
        _w.Damping = _h.Damping = 1 - 0.45 * _s.Bounce / 100.0;
        _r.Response = 0.40 / _s.AnimationSpeed;

        _compact = new CompactView(_ui) { Height = t.CompactHeight };
        _message = new MessageView(_ui);
        _layers = new()
        {
            [Face.Compact] = new(_compact),
            [Face.Message] = new(_message),
            [Face.Preview] = new(BuildPreview(t)),
            [Face.Dashboard] = new(_dash = BuildDashboard(page)),
        };
        _gloss = new Border { IsHitTestVisible = false };
        var content = new Panel { Children = { _gloss } };
        foreach (var layer in _layers.Values)
        {
            layer.Opacity.Response = 0.30 / _s.AnimationSpeed;
            layer.View.VerticalAlignment = VerticalAlignment.Top;
            if (layer.View != _compact)
            {
                layer.View.HorizontalAlignment = HorizontalAlignment.Center; // Its own width, so growing doesn't lay it out again.
            }
            content.Children.Add(layer.View);
        }
        (_edge.Parent as Panel)?.Children.Remove(_edge);
        content.Children.Add(_edge); // Over everything.
        ApplyEdge();
        _pill.Child = content;
        _pill.Background = Gradient(t);
        _pill.BorderBrush = Ui.Brush(t.BorderColor);
        _pill.BorderThickness = new Thickness(t.BorderWidth(), 0, t.BorderWidth(), t.BorderWidth());
        _pill.BoxShadow = !t.ShadowEnabled ? default : new BoxShadows(new BoxShadow
        {
            OffsetY = 4,
            Blur = t.ShadowBlur,
            Color = Color.FromArgb((byte)(t.ShadowOpacity * 255 / 100), 0, 0, 0),
        });

        _battery = Os.Battery();
        ShowClock();
        ShowBattery();
        ShowMusic();
        ShowFocus();
        ShowWater();
        ShowWeather();
        ShowLive();
        ShowCalendar();
        ShowClips();
        ShowNotifications();
        ShowScreenTime();
        _dash.SetVolume(_volume.Level, _volume.Muted);
        SetTargets();
        Snap();
    }

    Border BuildPreview(IslandTheme t)
    {
        _previewMusic = new MusicCard(_ui, _players, 46);
        _previewGreeting = _ui.Label(13, _ui.Accent);
        _previewTime = _ui.Label(40, _ui.Text, FontWeight.SemiBold);
        _previewDate = _ui.Label(13, _ui.Secondary);
        _previewBattery = _ui.Label(13, _ui.Secondary);
        _previewBattery.HorizontalAlignment = HorizontalAlignment.Right;
        _previewBattery.VerticalAlignment = VerticalAlignment.Bottom;
        _previewClock = new Panel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new StackPanel { Children = { _previewGreeting, _previewTime, _previewDate } }, _previewBattery },
        };
        return new Border
        {
            Width = t.ExpandedWidth,
            Height = t.ExpandedHeight,
            Padding = new Thickness(Math.Min(t.Padding, 24), 8),
            Child = new Panel { Children = { _previewMusic, _previewClock } },
        };
    }

    Dashboard BuildDashboard(DashPage page)
    {
        var d = new Dashboard(_ui, _s, _players, _volume, _notes, _machine, OpenSystemSettings, ChangeSettings);
        d.CloseClicked += () => Show(Face.Compact);
        d.SettingsClicked += OpenSettings;
        var f = d.FocusView;
        f.Toggled += () => ChangeFocus(ToggleFocus);
        f.Reset += () => ChangeFocus(_ => _focus.Reset());
        f.Skipped += () => ChangeFocus(FinishFocus);
        f.More += m => ChangeFocus(_ => _focus.AddTime(TimeSpan.FromMinutes(m)));
        f.ModePicked += m => ChangeFocus(_ => _focus.SetMode(m, FocusLength(m)));
        f.WaterAdded += AddWater;
        d.WeatherView.CityPicked += city => ChangeSettings(s => (s.WeatherCity, s.WeatherEnabled) = (city, true));
        d.CalendarView.RangeChanged += RefreshCalendar;
        d.CalendarView.Joined += Join;
        d.NotificationsView.Cleared += () =>
        {
            _history.Clear();
            ShowNotifications();
        };
        d.NotificationsView.QuietToggled += () => ChangeSettings(s => s.NotificationsQuiet = !s.NotificationsQuiet);
        d.NotificationsView.AppMuted += app => ChangeSettings(s => s.NotificationMutedApps.Add(app));
        d.SearchView.Typed += text => _search?.Type(text);
        d.SearchView.Chosen += Run;
        d.SearchView.Entered += () => _search?.Enter(Run);
        d.ClipboardView.Copied += CopyAgain;
        d.ClipboardView.PinToggled += item => ChangeClips(() => _ = item.Pinned ? _clips.Unpin(item) : _clips.Pin(item));
        d.ClipboardView.Removed += item => ChangeClips(() => _clips.Remove(item));
        d.ClipboardView.Cleared += () => ChangeClips(_clips.ClearUnpinned);
        d.ShowPage(page);
        d.PageChanged += () =>
        {
            UpdateSecondTimer();
            EnterLists();
        };
        return d;
    }

    static LinearGradientBrush Gradient(IslandTheme t)
    {
        double angle = t.GradientAngle * Math.PI / 180, x = Math.Cos(angle) / 2, y = Math.Sin(angle) / 2;
        return new LinearGradientBrush
        {
            Opacity = t.BackgroundOpacity / 100.0,
            StartPoint = new RelativePoint(0.5 - x, 0.5 - y, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5 + x, 0.5 + y, RelativeUnit.Relative),
            GradientStops =
            {
                new(Color.Parse(t.BackgroundColor), 0),
                new(Color.Parse(t.GradientEnabled ? t.GradientColor : t.BackgroundColor), 1),
            },
        };
    }

    void ShowClock()
    {
        var now = DateTime.Now;
        string time = Clock.Time(now, _s.ClockFormat, CultureInfo.CurrentCulture);
        _compact.SetTime(time);
        _previewTime.Text = time;
        _previewGreeting.Text = IslandText.Greeting(now.Hour, _s.GreetingName);
        _previewDate.Text = now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        _dash.SetClock(now);
        Start(_clock, 60_000 - now.Second * 1000 - now.Millisecond + 20); // Once a minute, right on it.
    }

    void ShowBattery()
    {
        _compact.SetBattery(_battery, _battery.LowLevel(_s.BatteryLowPercent, _s.BatteryCriticalPercent));
        _previewBattery.IsVisible = _battery.HasBattery;
        _previewBattery.Text = $"{_battery.Percent}%";
        _dash.SetBattery(_battery);
    }

    void ShowMusic()
    {
        var art = Music is null ? null : _players.Art;
        string? hex = _s.MusicArtColors && Music is not null ? _players.ArtHex : null;
        var color = _ui.SongColor(hex);
        _compact.SetMusic(Music, art, color);
        AnimateBars();
        _previewMusic.Show(Music, art, color);
        _previewMusic.IsVisible = Music is not null;
        _previewClock.IsVisible = Music is null;
        _dash.SetMusic(Music, art, color);
        // Gloss: themes that have it are lit from the top left in the accent, or the song's colour.
        Color light = Color.Parse(hex ?? _s.Theme.AccentColor);
        _gloss.Background = _s.Theme.GlossLight == 0 ? null : new LinearGradientBrush
        {
            StartPoint = RelativePoint.TopLeft,
            EndPoint = new RelativePoint(0.7, 1, RelativeUnit.Relative),
            Opacity = 0.5 * _s.Theme.GlossLight / 100.0,
            GradientStops = { new(light, 0), new(Color.FromArgb(0, light.R, light.G, light.B), 1) },
        };
        UpdateSecondTimer();
    }

    void ShowFocus()
    {
        var now = DateTimeOffset.Now;
        double before = _compact.NeededWidth;
        _compact.SetFocus(_focus.IsRunning && _s.FocusOnIsland ? FocusTimer.Format(_focus.Shown(now)) : null);
        _dash.FocusView.SetFocus(_focus, now);
        UpdateSecondTimer();
        if (_face == Face.Compact && before != _compact.NeededWidth)
        {
            Move();
        }
    }

    void TickMusic()
    {
        if (_face == Face.Preview)
        {
            _previewMusic.Tick();
        }
        else if (_face == Face.Dashboard)
        {
            _dash.TickMusic();
        }
    }

    /// <summary>What a click on the message does; null when it opens the dashboard as always.</summary>
    Action? _messageClick;

    /// <summary>The message is a reminder: nothing pushes it away.</summary>
    bool _isReminder;

    /// <summary>
    /// A message for a moment, unless the island is open: then it would cover what the user is doing.
    /// One with a <paramref name="click"/> stays while the mouse is on it.
    /// </summary>
    /// <param name="color">The text's colour, made readable on the theme; else the theme's.</param>
    void Say(string icon, string text, double seconds = 2.5, double? level = null, Bitmap? picture = null, Action? click = null, string? color = null)
    {
        if (_face is Face.Compact or Face.Message && !_isReminder && !_hidden)
        {
            _messageClick = click;
            FlashEdge();
            if (click is not null)
            {
                _hoverTimer.Stop(); // The small panel would cover it.
            }
            _message.Show(icon, text, level, picture, color);
            if (_face == Face.Message)
            {
                Move(); // To the new text's width.
            }
            Show(Face.Message);
            Start(_messageTimer, seconds * 1000);
        }
    }

    // Opening and closing

    void AddPointer()
    {
        _pill.PointerWheelChanged += OnWheel;
        _pill.PointerEntered += (_, _) => MouseCame();
        _pill.PointerExited += (_, _) => MouseLeft();
        _pill.PointerPressed += (_, e) =>
        {
            if (_face == Face.Dashboard || !e.GetCurrentPoint(_pill).Properties.IsLeftButtonPressed || StartDrag(e))
            {
                return;
            }
            Click();
            LeaveKeyboard();
        };
        _pill.PointerMoved += (_, e) => OnDragMove(e);
        _pill.PointerReleased += (_, _) =>
        {
            if (_pressedAt is null)
            {
                return;
            }
            if (!EndDrag())
            {
                Click();
            }
            LeaveKeyboard();
        };
        _pill.PointerCaptureLost += (_, _) => EndDrag();
    }

    /// <summary>The mouse is on the pill now. On a Mac <see cref="NativeWindow"/> may be the first to notice.</summary>
    internal void MouseCame()
    {
        if (_mouseOver)
        {
            return;
        }
        _mouseOver = true;
        TakeMouse();
        UpdatePresence();
        _leaveTimer.Stop();
        FlashEdge();
        if (_messageClick is not null)
        {
            _messageTimer.Stop(); // It stays to be read or clicked.
        }
        else if (_face is Face.Compact or Face.Message && !_calls.Any) // A call stays on it: a click mutes.
        {
            Start(_hoverTimer, _s.HoverDelayMs);
        }
    }

    internal void MouseLeft()
    {
        if (!_mouseOver)
        {
            return;
        }
        _mouseOver = false;
        TakeMouse();
        UpdatePresence();
        _hoverTimer.Stop();
        if (_messageClick is not null)
        {
            Start(_messageTimer, 4000);
        }
        else if (_face == Face.Preview)
        {
            Start(_leaveTimer, _s.CollapseDelayMs);
        }
    }

    /// <summary>
    /// After the menu, and on a Mac after every click on the island, IslandX is in front although nothing of it
    /// needs the keyboard: the app the user was in takes it again.
    /// </summary>
    void LeaveKeyboard()
    {
        if (_face != Face.Dashboard && IsActive && _settingsWindow is null)
        {
            _native.ReleaseKeyboard();
        }
    }

    /// <summary>A click on the closed island or its message.</summary>
    void Click()
    {
        if (_messageClick is { } click)
        {
            Show(Face.Compact); // Done with it.
            click();
        }
        else if (_calls.Any)
        {
            MuteCall();
        }
        else if (_meeting is not null)
        {
            OpenPage(DashPage.Calendar);
        }
        else
        {
            OpenDashboard();
        }
    }

    public void OpenDashboard()
    {
        SetHidden(false);
        Show(Face.Dashboard);
        _native.TakeKeyboard(); // For typing notes, and to notice a click elsewhere.
        RefreshWeather();
    }

    void Show(Face face)
    {
        _hoverTimer.Stop();
        _leaveTimer.Stop();
        if (face == _face)
        {
            return;
        }
        if (_face == Face.Dashboard && IsActive)
        {
            _native.ReleaseKeyboard();
        }
        if (_face == Face.Dashboard)
        {
            Start(_tidy, 15_000);
        }
        else if (face == Face.Dashboard)
        {
            _tidy.Stop();
        }
        _face = face;
        if (face != Face.Message)
        {
            (_messageClick, _isReminder) = (null, false);
        }
        if (IsMeasuring)
        {
            _dash.SystemView.Enter();
        }
        if (IsOpen(DashPage.Controls))
        {
            _dash.ControlsView.Enter();
        }
        EnterLists();
        TickMusic();
        UpdateSecondTimer();
        UpdatePresence();
        AnimateBars();
        Move();
    }

    /// <summary>The music bars move only while they can be seen and a song plays.</summary>
    void AnimateBars() => _compact.Animate(_s.MusicWaveform && !Still && !_hidden && _face == Face.Compact && Music?.IsPlaying == true);

    /// <summary>The pages that say how long ago something was, or read it anew.</summary>
    void EnterLists()
    {
        OpenSearch(IsOpen(DashPage.Search));
        if (IsOpen(DashPage.Calendar))
        {
            RefreshCalendar();
        }
        else if (IsOpen(DashPage.Notifications))
        {
            ShowNotifications();
        }
        else if (IsOpen(DashPage.Clipboard))
        {
            ShowClips();
        }
        else if (IsOpen(DashPage.ScreenTime))
        {
            ReadFrontState(); // The extension may have started since.
        }
    }

    /// <summary>
    /// The mouse reaches the pill only; clicks next to it go to the window below. Where the window may miss
    /// that the mouse left, all of it listens while the mouse is on the pill: the first move off the pill then
    /// still lands on this window and is noticed.
    /// </summary>
    void TakeMouse()
    {
        if (_hidden)
        {
            _native.SetInput(default); // Clicks go through.
            return;
        }
        bool all = _mouseOver && NativeWindow.MissesLeaving;
        double w = all ? Width : _w.Target, h = all ? Height : _h.Target;
        _native.SetInput(new Rect((Width - w) / 2, 0, w, h));
    }

    /// <summary>Top centre of the main screen (or where it was dragged to), below the desktop's own bar.</summary>
    void Place()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen)
        {
            return;
        }
        double k = _placing = Os.PlacingScale(this, screen);
        int width = (int)Math.Round(Width * k);
        // Moved along the top by dragging; never so far that the closed island leaves the screen.
        int room = Math.Max(0, (int)((screen.Bounds.Width - _compact.NeededWidth * k) / 2));
        int offset = _s.AllowDrag ? Math.Clamp((int)Math.Round(_s.OffsetX * k), -room, room) : 0;
        var place = new PixelPoint(screen.Bounds.X + (screen.Bounds.Width - width) / 2 + offset, screen.WorkingArea.Y);
        if (place != Position)
        {
            Position = place;
        }
    }

    // Moving

    void Move()
    {
        SetTargets();
        if (Still)
        {
            Snap();
        }
        else if (!_animating)
        {
            _animating = true;
            _lastFrame = null;
            RequestAnimationFrame(OnFrame);
        }
    }

    /// <summary>The user or the desktop turned movement off.</summary>
    bool Still => _s.Motion is MotionPreference.Off or MotionPreference.Reduced || (_s.Motion == MotionPreference.System && !_desktopAnimates);

    // The edge light

    void ApplyEdge() => _edge.Set(_s.EdgeLight && !_hidden && !Still, _s.EdgeLightStyle, _s.EdgeLightSpeed, _s.EdgeLightWhen == EdgeLightWhen.Always, _s.EdgeLightColor, _s.EdgeLightIntensity);

    void FlashEdge() => _edge.Flash();

    void SetTargets()
    {
        var t = _s.Theme;
        (_w.Target, _h.Target, _r.Target) = _face switch
        {
            Face.Message => (_message.Width, _message.Height, _message.Height / 2),
            Face.Preview => (t.ExpandedWidth, t.ExpandedHeight, t.ExpandedCornerRadius),
            Face.Dashboard => (Dashboard.DashWidth, Dashboard.DashHeight, 34),
            _ => (_compact.NeededWidth, t.CompactHeight, Math.Min(t.CompactCornerRadius, t.CompactHeight / 2.0)),
        };
        foreach (var (face, layer) in _layers)
        {
            layer.Opacity.Target = face == _face ? 1 : 0;
            layer.View.IsHitTestVisible = face == _face;
        }
        TakeMouse();
    }

    Spring[] Springs() => [_w, _h, _r, .. _layers.Values.Select(l => l.Opacity)];

    void Snap()
    {
        foreach (var s in Springs())
        {
            s.Snap(s.Target);
        }
        DrawFrame();
    }

    void OnFrame(TimeSpan now)
    {
        double dt = _lastFrame is { } last ? (now - last).TotalSeconds : 1 / 60.0;
        _lastFrame = now;
        _animating = Spring.Advance(dt, Springs());
        DrawFrame();
        if (_animating)
        {
            RequestAnimationFrame(OnFrame);
        }
    }

    void DrawFrame()
    {
        _pill.Width = Math.Max(1, _w.Value);
        _pill.Height = Math.Max(1, _h.Value);
        _pill.CornerRadius = new CornerRadius(0, 0, _r.Value, _r.Value); // Grows out of the top edge.
        _edge.Radius = _r.Value;
        foreach (var layer in _layers.Values)
        {
            // The old one is gone before the new one shows, so two texts never lie on each other.
            layer.View.Opacity = Math.Clamp(2 * layer.Opacity.Value - 1, 0, 1);
            layer.View.IsVisible = layer.View.Opacity > 0 || layer.Opacity.Target > 0;
        }
    }
}
