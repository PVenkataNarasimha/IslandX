using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;
using Microsoft.Win32;
using static IslandX.App.NativeMethods;

namespace IslandX.App;

/// <summary>
/// The floating island. A port of the C++ island's interaction model:
/// hover previews it, a click opens ("pins") it, and a click outside, Esc or
/// another click closes it. Hovering never takes keyboard focus; only a
/// click that opens the island activates it, so that clicking elsewhere
/// deactivates it and closes it.
/// Everything here is event driven: timers run only while they have a job,
/// and frames are drawn only while a spring moves.
/// </summary>
public partial class IslandWindow : Window
{
    const int HotkeyToggleId = 1, HotkeyVisibilityId = 2, HotkeyCaptureId = 3;

    readonly Spring _w = new(), _h = new(), _r = new(), _fade = new(), _presence = new();
    readonly DispatcherTimer _hoverTimer = new(), _collapseTimer = new(), _clockTimer = new(), _idleTimer = new();
    readonly DispatcherTimer _fullscreenRecheck = new() { Interval = TimeSpan.FromMilliseconds(700) };
    readonly DispatcherTimer _fullscreenPoll = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer _layoutTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly ForegroundWatcher _foreground = new();

    IslandSettings _s = new();
    IntPtr _hwnd, _prevForeground, _activeWindow;
    DisplayMonitor? _monitor;
    bool _isExpanded, _pinned, _hover, _animating, _positioning;
    bool _userHidden, _fullscreenHidden, _excludedAppInFront;
    double _zoom;
    TimeSpan? _lastFrame, _lastTick;
    int _skipped;
    string? _registeredToggle, _registeredVisibility, _registeredCapture;

    // Dragging: the press position (physical pixels), the offsets it started from, and the live offsets.
    POINT _pressPoint;
    bool _pressed;
    (int X, int Y) _dragStart;
    (int X, int Y)? _dragOffset;

    // Where the pointer was when a hover preview opened (physical pixels); see GuardPageDots.
    POINT _previewPoint;

    /// <summary>Raised on a right-click on the island.</summary>
    public event Action? ContextMenuRequested;

    /// <summary>Raised when a drag ends, with the new OffsetX and OffsetY to save.</summary>
    public event Action<int, int>? Moved;

    /// <summary>Raised with the shortcut's text when Windows refuses it (another app uses it).</summary>
    public event Action<string>? HotkeyFailed;

    public bool IsExpanded => _isExpanded;

    public bool IsUserHidden => _userHidden;

    public IslandWindow()
    {
        InitializeComponent();
        _presence.Snap(1);
        InitMusic();
        InitStatus();
        InitDashboard();
        InitControls();
        InitCalendar();
        InitPhoneLink();

        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            if (_hover && !_isExpanded && _dragOffset is null)
            {
                Expand(pinned: false);
            }
        };
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            if (!_pinned)
            {
                Collapse(restoreFocus: false);
            }
        };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _idleTimer.Tick += (_, _) =>
        {
            _idleTimer.Stop();
            if (_s.AutoHide && !_isExpanded && !_hover && !ShowingActivity)
            {
                AnimatePresence(_s.AutoHideOpacity / 100.0);
            }
        };
        _fullscreenRecheck.Tick += (_, _) =>
        {
            _fullscreenRecheck.Stop(); // Catches apps that go fullscreen just after they come to the front.
            CheckFullscreen();
        };
        _fullscreenPoll.Tick += (_, _) => CheckFullscreen(); // Catches a window turning fullscreen later.
        _layoutTimer.Tick += (_, _) =>
        {
            _layoutTimer.Stop();
            Reposition();
            CheckFullscreen();
        };
        _foreground.ForegroundChanged += OnForegroundChanged;

        var pill = View.Pill;
        pill.Cursor = Cursors.Hand;
        pill.MouseEnter += (_, _) => OnHoverEnter();
        pill.MouseLeave += (_, _) => OnHoverLeave();
        pill.PreviewMouseLeftButtonDown += (_, _) => OnPress();
        pill.MouseMove += (_, e) =>
        {
            OnDragMove(e);
            ReleasePageDots();
        };
        pill.LostMouseCapture += (_, _) => EndDrag();
        pill.MouseLeftButtonUp += OnPillClick;
        pill.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ContextMenuRequested?.Invoke();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _isExpanded)
            {
                e.Handled = true;
                Collapse(restoreFocus: true);
            }
            else if (_isExpanded && _dashboard && View.Dashboard.PageKey(e.Key, Keyboard.Modifiers))
            {
                e.Handled = true;
            }
        };
        Deactivated += (_, _) =>
        {
            // A click outside the open island.
            if (_isExpanded && _pinned)
            {
                Collapse(restoreFocus: false);
            }
        };
        // When a window closes, Windows gives the keyboard to the one that had it before. If that is the island, by now
        // closed again, what the user types would be lost.
        Activated += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!_pinned)
            {
                RestoreForeground();
            }
        });
        DpiChanged += (_, _) => Reposition();
        SystemEvents.DisplaySettingsChanged += OnDisplayOrPowerChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    /// <summary>Applies settings: theme, timing, position, shortcuts. Expects normalized settings.</summary>
    public void Apply(IslandSettings settings)
    {
        _s = settings;
        View.Dashboard.SetOutlines(settings.Outlines);
        View.SetShape(settings.Shape, settings.IdleLayout);
        View.SetMinimal(settings.Presence == IslandPresence.Minimal);
        View.ApplyTheme(settings.Theme);
        View.SetMusicBarColor(settings.MusicBarColor);
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, settings.HoverDelayMs));
        _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, settings.CollapseDelayMs));
        _idleTimer.Interval = TimeSpan.FromSeconds(settings.AutoHideDelaySeconds);

        TuneSprings();
        View.SetReducedMotion(ReducedMotion || settings.Motion == MotionPreference.Off);
        UpdateTargets();
        _presence.Target = 1;
        SnapToTargets();
        Reposition();
        RegisterHotkeys();
        if (settings.HideInFullscreen)
        {
            _fullscreenPoll.Start();
        }
        else
        {
            _fullscreenPoll.Stop();
        }
        OnForegroundChanged(ForegroundWatcher.Foreground());
        ResetIdle();
        RefreshMusic();
        RefreshBattery();
        RefreshStats();
        ApplyDashboard();
        ApplyLive();
        ApplyAlerts();
        ApplyNotifications();
        ApplyCalendar();
        ApplyWellbeing();
        ApplyControls();
        ApplyPhoneLink();
        UpdateClock(); // The clock format may have changed.
    }

    /// <summary>For the tray icon, the settings window and the keyboard shortcut.</summary>
    public void ToggleExpanded()
    {
        if (!IsVisible)
        {
            return;
        }
        if (_isExpanded && _pinned)
        {
            Collapse(restoreFocus: true);
        }
        else
        {
            Expand(pinned: true, dashboard: true);
        }
    }

    /// <summary>Hide or show the island (tray menu and shortcut). Fullscreen apps can hide it too.</summary>
    public void SetUserHidden(bool hidden)
    {
        _userHidden = hidden;
        UpdateVisibility();
    }

    void UpdateVisibility()
    {
        bool show = !_userHidden && !_fullscreenHidden;
        if (show == IsVisible)
        {
            return;
        }
        if (show)
        {
            // Fade in rather than pop in.
            _presence.Snap(0);
            View.Opacity = 0;
            Show();
            Reposition();
            AnimatePresence(1);
            ResetIdle();
        }
        else
        {
            // Hide at once: never draw over a game that just went fullscreen.
            Collapse(restoreFocus: false);
            _idleTimer.Stop();
            ClearActivities(); // A hidden island drops its messages.
            View.StopEdge();
            UpdateTargets();
            _presence.Target = 1;
            SnapToTargets();
            Hide();
        }
        RefreshMusic(); // Bars stop while hidden (e.g. in a fullscreen game).
        RefreshStats();
    }

    // Interaction

    void OnHoverEnter()
    {
        _hover = true;
        View.FlashEdge();
        _collapseTimer.Stop();
        ResetIdle();
        if (!_isExpanded && _s.Trigger != ExpandTrigger.Click)
        {
            _hoverTimer.Start();
        }
    }

    void OnHoverLeave()
    {
        _hover = false;
        _hoverTimer.Stop();
        if (_isExpanded && !_pinned)
        {
            _collapseTimer.Start();
        }
        ResetIdle();
    }

    void OnPillClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_dragOffset is not null)
        {
            EndDrag();
            return; // A drag, not a click.
        }
        _pressed = false;
        if (_dashboard)
        {
            return; // Clicks inside the dashboard never close it: use its close button, Esc or a click outside.
        }
        if (_s.Trigger == ExpandTrigger.Hover)
        {
            return;
        }
        if (!_isExpanded || !_pinned)
        {
            if (OpenFileOnClick() || OpenPhoneLinkOnClick() || MuteCallOnClick())
            {
                return;
            }
            var meeting = CountdownShown; // Read before opening: opening pauses the activity.
            bool summary = SummaryOnIsland;
            string? reminder = ReminderOnIsland;
            bool phoneClip = KindOnIsland == PhoneClipKind;
            Expand(pinned: true, dashboard: true); // Opens it, or turns a hover preview into the dashboard.
            if (meeting is not null)
            {
                View.Dashboard.ShowEvent(meeting);
            }
            else if (reminder is not null)
            {
                OpenNoteReminder(reminder);
            }
            else if (summary)
            {
                View.Dashboard.ShowPage(DashPage.ScreenTime); // The summary's breakdown: apps, hours and the week.
            }
            else if (phoneClip && _s.ClipboardHistoryEnabled)
            {
                View.Dashboard.ShowPage(DashPage.Clipboard); // The whole text, on top.
            }
        }
        else
        {
            Collapse(restoreFocus: true);
        }
    }

    /// <summary><paramref name="dashboard"/>: open the dashboard (a click, the shortcut, the tray) rather than the small panel.</summary>
    void Expand(bool pinned, bool dashboard = false)
    {
        _hoverTimer.Stop();
        _collapseTimer.Stop();
        _pinned = pinned;
        if (pinned)
        {
            MayHaveKeyboard(true);
        }
        if (pinned && !IsActive)
        {
            // Being active is what lets a click outside close the island.
            _prevForeground = GetForegroundWindow();
            if (!Activate())
            {
                _pinned = false; // Windows refused focus: close when the pointer leaves instead.
                MayHaveKeyboard(false);
            }
        }
        if (IsActive)
        {
            Keyboard.Focus(this); // Not the box that had it when the island closed, as WPF tries: that one is hidden, and what is typed would be lost.
        }
        if (dashboard && _s.DashboardEnabled)
        {
            SetDashboard(true);
        }
        GuardPageDots();
        SetExpanded(true);
        ResetIdle();
    }

    /// <summary>
    /// The page dots sit at the top centre of the open island, right where the pointer
    /// rests on the closed one. So when the island opens as a preview under the pointer
    /// (a hover, or a new track), a click aimed at the island would land on a dot and
    /// switch the page. When a click can open the island, the preview's dots therefore
    /// let clicks through to the island until the pointer moves away from where the
    /// preview opened; after that, a click on a dot is meant for it.
    /// </summary>
    void GuardPageDots()
    {
        bool guard = !_pinned && _s.Trigger != ExpandTrigger.Hover;
        if (guard)
        {
            GetCursorPos(out _previewPoint);
        }
        View.PageDots.IsHitTestVisible = !guard;
    }

    void ReleasePageDots()
    {
        if (View.PageDots.IsHitTestVisible)
        {
            return;
        }
        GetCursorPos(out POINT p);
        double scale = _monitor?.Scale ?? 1;
        if (Math.Abs(p.X - _previewPoint.X) / scale + Math.Abs(p.Y - _previewPoint.Y) / scale >= 6)
        {
            View.PageDots.IsHitTestVisible = true;
        }
    }

    void Collapse(bool restoreFocus)
    {
        _collapseTimer.Stop();
        bool wasPinned = _pinned;
        _pinned = false;
        if (!_isExpanded)
        {
            return;
        }
        SetExpanded(false);
        if (restoreFocus && wasPinned)
        {
            RestoreForeground();
        }
        MayHaveKeyboard(false);
        ResetIdle();
    }

    /// <summary>Only the island opened for good may have the keyboard: a click on the closed one or its preview leaves it with the app in front.</summary>
    void MayHaveKeyboard(bool may)
    {
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(may ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE));
    }

    /// <summary>Gives the keyboard back to the window that had it before the island took it.</summary>
    void RestoreForeground()
    {
        if (IsActive)
        {
            SetForegroundWindow(ForegroundWatcher.Next(_prevForeground));
        }
    }

    void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded)
        {
            return;
        }
        _isExpanded = expanded;
        if (expanded)
        {
            PauseActivity();
            UpdateClock();
        }
        else
        {
            UpdateClock(); // Stops the timer unless the idle clock shows.
            SetDashboard(false);
        }
        RefreshMusic();
        RefreshStats();
        UpdateTargets();
        Animate();
        if (!expanded)
        {
            NextActivity(); // What waited while the island was open.
        }
    }

    // Auto-hide: the compact island fades after a while without use.

    void ResetIdle()
    {
        _idleTimer.Stop();
        double rest = RestingPresence;
        if (_presence.Target != rest)
        {
            AnimatePresence(rest);
        }
        if (_s.AutoHide && rest == 1 && IsVisible && !_isExpanded && !_hover)
        {
            _idleTimer.Start();
        }
        ApplyEdge();
    }

    /// <summary>Hidden presence: invisible (and click-through) at rest; activities and the open island still show.</summary>
    double RestingPresence => _s.Presence == IslandPresence.Hidden && !_isExpanded && !ShowingActivity ? 0 : 1;

    /// <summary>The edge light runs only while the island can be seen.</summary>
    void ApplyEdge()
    {
        bool on = _s.EdgeLight && IsVisible && RestingPresence > 0;
        View.SetEdgeLight(on, _s.EdgeLightStyle, _s.EdgeLightColor, _s.EdgeLightIntensity, _s.EdgeLightSpeed, _s.EdgeLightWhen == EdgeLightWhen.Always);
    }

    void AnimatePresence(double target)
    {
        _presence.Target = target;
        Animate();
    }

    // Dragging the compact island moves it; the new position is saved.

    void OnPress()
    {
        if (_s.AllowDrag && !_isExpanded)
        {
            GetCursorPos(out _pressPoint);
            _pressed = true;
            _dragStart = (_s.OffsetX, _s.OffsetY);
        }
    }

    void OnDragMove(MouseEventArgs e)
    {
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed)
        {
            _pressed = false;
            return;
        }
        GetCursorPos(out POINT p);
        double scale = _monitor?.Scale ?? 1;
        double dx = (p.X - _pressPoint.X) / scale, dy = (p.Y - _pressPoint.Y) / scale;
        if (_dragOffset is null)
        {
            if (Math.Abs(dx) + Math.Abs(dy) < 6)
            {
                return; // Still a click.
            }
            _hoverTimer.Stop();
            View.Pill.CaptureMouse();
        }
        int x = Math.Clamp((int)Math.Round(_dragStart.X + (_s.Anchor == Anchor.Right ? -dx : dx)), -4000, 4000);
        int y = Math.Clamp((int)Math.Round(_dragStart.Y + dy), 0, 400);
        _dragOffset = (x, y);
        Reposition();
    }

    void EndDrag()
    {
        _pressed = false;
        if (_dragOffset is not { } offset)
        {
            return;
        }
        _dragOffset = null;
        View.Pill.ReleaseMouseCapture();
        Moved?.Invoke(offset.X, offset.Y);
    }

    // Windows events

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                handled = true;
                return new IntPtr(MA_NOACTIVATE); // Pressing never takes the keyboard: Expand does, when the island opens for good.
            case WM_HOTKEY:
                handled = true;
                if (wParam.ToInt32() == HotkeyToggleId)
                {
                    ToggleExpanded();
                }
                else if (wParam.ToInt32() == HotkeyVisibilityId)
                {
                    SetUserHidden(!_userHidden);
                }
                else if (wParam.ToInt32() == HotkeyCaptureId)
                {
                    QuickCapture();
                }
                else
                {
                    RunShortcut(wParam.ToInt32());
                }
                break;
            case ClipboardWatcher.WM_CLIPBOARDUPDATE:
                OnClipboardChanged();
                break;
            case LockKeys.WM_INPUT when _lockKeys:
                OnRawInput(lParam); // Not handled: Windows frees the input in DefWindowProc.
                break;
            // The closed island: scrolling is the volume, sideways a song skip. The small panel (hover, a new
            // song) keeps the wheel for its pages but skips songs sideways too: else a second skip is lost.
            case WM_MOUSEWHEEL or WM_MOUSEHWHEEL when _s.IslandScroll && (!_isExpanded || (!_dashboard && (msg == WM_MOUSEHWHEEL || ((int)wParam.ToInt64() & MK_SHIFT) != 0))):
                handled = true;
                OnIslandWheel(msg == WM_MOUSEHWHEEL, (short)((wParam.ToInt64() >> 16) & 0xFFFF), (short)wParam.ToInt64());
                break;
            case WM_MOUSEWHEEL when _isExpanded && !_dashboard: // The dashboard's lists scroll normally.
                // Here rather than in WPF, which ignores the wheel while the island is a (not active) hover preview.
                handled = true;
                View.ScrollPage((short)((wParam.ToInt64() >> 16) & 0xFFFF));
                break;
            case PowerStatus.WM_POWERBROADCAST when wParam.ToInt32() is PowerStatus.PBT_APMPOWERSTATUSCHANGE or PowerStatus.PBT_POWERSETTINGCHANGE:
                OnPowerChanged();
                break;
            case WM_SETTINGCHANGE when wParam.ToInt32() == SPI_SETCLIENTAREAANIMATION:
                TuneSprings(); // Windows' "Animation effects" was switched.
                break;
        }
        return IntPtr.Zero;
    }

    void RegisterHotkeys()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return; // Called again from OnSourceInitialized.
        }
        var actions = WantedActionShortcuts();
        ReleaseChangedActionShortcuts(actions);
        // Only when they change, so a slider drag doesn't re-register (or re-report a conflict).
        if (_registeredToggle != _s.ToggleHotkey)
        {
            _registeredToggle = _s.ToggleHotkey;
            RegisterHotkey(HotkeyToggleId, _s.ToggleHotkey);
        }
        if (_registeredVisibility != _s.VisibilityHotkey)
        {
            _registeredVisibility = _s.VisibilityHotkey;
            RegisterHotkey(HotkeyVisibilityId, _s.VisibilityHotkey);
        }
        if (_s.CaptureSelection && _s.CaptureHotkey.Length > 0)
        {
            SelectedText.WarmUp();
        }
        if (_registeredCapture != _s.CaptureHotkey)
        {
            _registeredCapture = _s.CaptureHotkey;
            RegisterHotkey(HotkeyCaptureId, _s.CaptureHotkey);
        }
        RegisterChangedActionShortcuts(actions);
    }

    void RegisterHotkey(int id, string text)
    {
        UnregisterHotKey(_hwnd, id);
        if (Hotkey.TryParse(text, out var hotkey)
            && !RegisterHotKey(_hwnd, id, (uint)hotkey.Modifiers | MOD_NOREPEAT, (uint)hotkey.VirtualKey))
        {
            HotkeyFailed?.Invoke(text);
        }
    }

    void OnForegroundChanged(IntPtr fg)
    {
        if (fg == IntPtr.Zero || ForegroundWatcher.IsOwnWindow(fg))
        {
            return;
        }
        TrackForeground(fg);
        CheckDistraction(fg);
        _excludedAppInFront = _s.ExcludedApps.Count > 0 && _s.ExcludedApps.Contains(ForegroundWatcher.ProcessName(fg));
        if (string.Equals(_s.Monitor, IslandSettings.ActiveMonitor, StringComparison.OrdinalIgnoreCase)
            && !ForegroundWatcher.IsShellWindow(fg))
        {
            _activeWindow = fg;
            if (DisplayMonitors.FromWindow(fg) is { } m && m.Handle != _monitor?.Handle)
            {
                Reposition(); // The active window moved to another display: follow it.
            }
        }
        CheckFullscreen();
        _fullscreenRecheck.Stop();
        _fullscreenRecheck.Start();
    }

    void CheckFullscreen()
    {
        bool hide = _excludedAppInFront
                    || (_s.HideInFullscreen && _monitor is not null && ForegroundWatcher.IsFullscreen(_monitor.Handle));
        if (hide != _fullscreenHidden)
        {
            _fullscreenHidden = hide;
            UpdateVisibility();
        }
    }

    // Display changes arrive in bursts (and on a system thread): debounce on the UI thread.
    void OnDisplayOrPowerChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        _layoutTimer.Stop();
        _layoutTimer.Start();
    });

    void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.Suspend or PowerModes.Resume)
        {
            OnSuspendOrResume(e.Mode == PowerModes.Suspend);
        }
        if (e.Mode == PowerModes.Resume)
        {
            OnDisplayOrPowerChanged(sender, e); // Displays may have changed while asleep.
        }
    }

    // Animation: frames are rendered only while a spring moves.

    bool ReducedMotion => _s.Motion == MotionPreference.Reduced
                          || (_s.Motion == MotionPreference.System && !SystemParameters.ClientAreaAnimation);

    /// <summary>
    /// Draw every Nth display frame. Automatic aims for 60-75 fps: every 2nd frame at 144 Hz
    /// (72 fps, half the CPU of 144 fps, as measured), every frame at 60 Hz.
    /// </summary>
    int FrameStep => _s.AnimationFrameStep > 0
        ? _s.AnimationFrameStep
        : Math.Max(1, (_monitor?.RefreshHz ?? 60) / 60);

    void TuneSprings()
    {
        bool reduced = ReducedMotion;
        double speed = Motion.Speed = _s.AnimationSpeed;
        double damping = reduced ? 1 : 1 - 0.45 * _s.Bounce / 100.0;
        double geometry = (reduced ? 0.2 : 0.46) / speed;
        foreach (var s in new[] { _w, _h })
        {
            s.Response = geometry;
            s.Damping = damping;
            s.Epsilon = 0.3;
        }
        _r.Response = reduced ? geometry : 0.40 / speed;
        _r.Damping = 1;
        _r.Epsilon = 0.3;
        _fade.Response = (reduced ? 0.2 : 0.30) / speed;
        _fade.Damping = 1;
        _fade.Epsilon = 0.004;
        _presence.Response = (reduced ? 0.3 : 0.9) / speed;
        _presence.Damping = 1;
        _presence.Epsilon = 0.004;
        _dash.Response = _fade.Response;
        _dash.Damping = 1;
        _dash.Epsilon = 0.004;
        _act.Response = _fade.Response;
        _act.Damping = 1;
        _act.Epsilon = 0.004;
        _charge.Response = 1.6 / speed; // Critically damped: an ease-out fill over about a second.
        _charge.Damping = 1;
        _charge.Epsilon = 0.004;
        _zoom = reduced || _s.Motion == MotionPreference.Off ? 0 : 0.06 * _s.AnimationIntensity / 50.0;
    }

    /// <summary>The widest the island gets in any state: the window is sized for it.</summary>
    double MaxContentWidth()
    {
        var t = _s.Theme;
        double width = Math.Max(IslandView.ActivityWidth(t), t.ExpandedWidth);
        return _s.DashboardEnabled ? Math.Max(width, DashboardView.DashWidth) : width;
    }

    /// <summary>The closed island's width for the current activity: the standard width, or wider for a long one, as far as the window allows.</summary>
    double ActivityTargetWidth()
    {
        double width = Math.Clamp(View.ActivityNeededWidth(), IslandView.ActivityWidth(_s.Theme), MaxContentWidth());
        View.SetActivityWidth(width);
        return width;
    }

    void UpdateTargets()
    {
        var t = _s.Theme;
        bool activity = ShowingActivity;
        bool dash = _isExpanded && _dashboard;
        _w.Target = dash ? DashboardView.DashWidth
            : _isExpanded ? t.ExpandedWidth
            : activity ? ActivityTargetWidth()
            : MusicShown || FocusShown || _s.IdleStyle == IdleStyle.Clock ? IslandView.MusicCompactWidth(t)
            : t.CompactWidth;
        double compactH = activity ? IslandView.ActivityHeight(t) : t.CompactHeight;
        if (_s.Shape == IslandShape.Line && !activity && !MusicShown && !FocusShown)
        {
            compactH = IslandView.LineHeight; // A slim bar; hover or click still opens it.
        }
        _h.Target = dash ? DashboardView.DashHeight : _isExpanded ? t.ExpandedHeight : compactH;
        // The view caps the radius at half the height, so 100 means "fully round".
        _r.Target = dash ? DashboardView.DashRadius : _isExpanded ? t.ExpandedCornerRadius : Math.Min(t.CompactCornerRadius, compactH / 2.0);
        if (_s.Presence == IslandPresence.Minimal && !_isExpanded && !activity)
        {
            (_w.Target, _h.Target, _r.Target) = (48, 12, 6); // A small tab with an arrow: hover to peek.
        }
        _fade.Target = _isExpanded ? 1 : 0;
        _act.Target = activity ? 1 : 0;
        _dash.Target = dash ? 1 : 0;
    }

    void Animate()
    {
        if (_s.Motion == MotionPreference.Off)
        {
            SnapToTargets();
        }
        else
        {
            StartAnimation();
        }
    }

    void SnapToTargets()
    {
        StopAnimation();
        foreach (var s in new[] { _w, _h, _r, _fade, _presence, _act, _charge, _dash })
        {
            s.Snap(s.Target);
        }
        DrawFrame();
    }

    void DrawFrame()
    {
        View.SetFrame(_w.Value, _h.Value, _r.Value, _fade.Value, _zoom, _act.Value, _charge.Value, _dash.Value);
        View.Opacity = Math.Clamp(_presence.Value, 0, 1);
    }

    void StartAnimation()
    {
        if (_animating)
        {
            return;
        }
        _animating = true;
        _lastFrame = null;
        CompositionTarget.Rendering += OnRendering;
    }

    void StopAnimation()
    {
        if (_animating)
        {
            _animating = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    void OnRendering(object? sender, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame || now == _lastTick)
        {
            return; // Rendering can be raised more than once per frame.
        }
        _lastTick = now;
        if (_lastFrame is not null && ++_skipped < FrameStep)
        {
            return; // Frame-rate limit: nothing changes, so WPF draws nothing this frame.
        }
        _skipped = 0;
        double dt = _lastFrame is { } last ? (now - last).TotalSeconds : 0;
        _lastFrame = now;
        bool moving = Spring.Advance(dt, _w, _h, _r, _fade, _presence, _act, _charge, _dash);
        DrawFrame();
        if (!moving)
        {
            StopAnimation();
        }
    }

    // Clock: one wake a minute, only while the open island or the idle clock shows it

    void UpdateClock()
    {
        DateTime now = DateTime.Now;
        View.UpdateClock(now, _s.ClockFormat);
        bool idleClock = _s.IdleStyle == IdleStyle.Clock && _s.Shape != IslandShape.Line;
        // Weather only if fetched within 2 hours (it is read when the dashboard opens; no extra requests).
        var w = _s.WeatherEnabled && _weather is { } fresh && DateTimeOffset.Now - fresh.Updated < TimeSpan.FromHours(2) ? fresh : null;
        View.SetCompactClock(idleClock ? Clock.Time(now, _s.ClockFormat, System.Globalization.CultureInfo.CurrentCulture) : null, now,
            w is null ? null : DashboardView.WeatherIcon(w), w is null ? null : $"{Math.Round(w.Temperature)}°");
        // Wake once, just after the next minute starts; only while a clock shows.
        _clockTimer.Interval = TimeSpan.FromMilliseconds(60_050 - now.Second * 1000 - now.Millisecond);
        if (_isExpanded || idleClock)
        {
            _clockTimer.Start();
        }
        else
        {
            _clockTimer.Stop();
        }
    }

    // Placement, in physical pixels so it is exact at every display scale.

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // Keep it out of Alt+Tab.
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW));
        MayHaveKeyboard(false);
        HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
        Reposition();
        RegisterHotkeys();
        StartMusic();
        StartBattery();
        UpdateClipboardListener();
        UpdateLockKeys();
        TrackForeground(ForegroundWatcher.Foreground());
    }

    void Reposition()
    {
        if (_hwnd == IntPtr.Zero || _positioning)
        {
            return;
        }
        _positioning = true;
        try
        {
            var t = _s.Theme;
            var (offsetX, offsetY) = _dragOffset ?? (_s.OffsetX, _s.OffsetY);
            if (_s.Shape != IslandShape.Island)
            {
                offsetY = 0; // Notch and Line grow out of the top edge.
            }
            double marginDip = t.EffectMargin(); // At least 24: room for the shoulders too.
            DisplayMonitor mon = DisplayMonitors.Resolve(_s.Monitor, _activeWindow);
            _monitor = mon;
            // One size for every state: resizing (and so moving) the window mid-animation
            // showed its last frame at the new position for a moment, a 100 px jump.
            double contentW = MaxContentWidth(), contentH = Math.Max(IslandView.ActivityHeight(t), t.ExpandedHeight);
            if (_s.DashboardEnabled)
            {
                contentH = Math.Max(contentH, DashboardView.DashHeight);
            }
            double canvasW = contentW + 2 * marginDip;
            double canvasH = offsetY + contentH + marginDip;
            int w = (int)Math.Ceiling(canvasW * mon.Scale);
            int h = (int)Math.Ceiling(canvasH * mon.Scale);
            int offset = (int)Math.Round(offsetX * mon.Scale);
            int margin = (int)Math.Round(marginDip * mon.Scale);
            PixelRect b = mon.Bounds;

            // The anchored edge stays put while the island grows.
            int x = _s.Anchor switch
            {
                Anchor.Left => b.Left + offset - margin,
                Anchor.Right => b.Right - offset + margin - w,
                _ => b.Left + (b.Width - w) / 2 + offset,
            };
            View.HorizontalAlignment = _s.Anchor switch
            {
                Anchor.Left => HorizontalAlignment.Left,
                Anchor.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center,
            };
            View.Margin = new Thickness(marginDip, offsetY, marginDip, 0);

            // Twice: when the window moves to a display with another scale,
            // WPF handles WM_DPICHANGED inside the first call and resizes the
            // window to its own suggestion.
            SetWindowPos(_hwnd, HWND_TOPMOST, x, b.Top, w, h, SWP_NOACTIVATE);
            SetWindowPos(_hwnd, HWND_TOPMOST, x, b.Top, w, h, SWP_NOACTIVATE);
        }
        finally
        {
            _positioning = false;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // SystemEvents and CompositionTarget are static: unsubscribe or this window leaks.
        SystemEvents.DisplaySettingsChanged -= OnDisplayOrPowerChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _foreground.Dispose();
        StopMusic();
        StopStatus();
        StopDashboard();
        StopControls();
        StopNotifications();
        StopLive();
        _wheelVolume?.Dispose();
        StopAlerts();
        StopWellbeing();
        StopPhoneLink();
        StopAnimation();
        foreach (var timer in new[] { _hoverTimer, _collapseTimer, _clockTimer, _idleTimer, _fullscreenRecheck, _fullscreenPoll, _layoutTimer })
        {
            timer.Stop();
        }
        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HotkeyToggleId);
            UnregisterHotKey(_hwnd, HotkeyVisibilityId);
            UnregisterHotKey(_hwnd, HotkeyCaptureId);
            UnregisterActionShortcuts();
        }
        base.OnClosed(e);
    }
}
