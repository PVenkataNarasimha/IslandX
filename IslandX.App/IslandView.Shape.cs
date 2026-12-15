using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// The island's shape (Notch, Island, Line), the idle clock's corner layout, and the
/// activities that are more than an icon and a line: the volume level, your message
/// and the greeting.
/// </summary>
public partial class IslandView
{
    IslandShape _shape = IslandShape.Island;
    IdleLayout _idleLayout = IdleLayout.Center;
    double _earSize = -1;
    Brush? _earFill;

    /// <summary>Line: the closed island at rest is this tall (DIP).</summary>
    public const double LineHeight = 6;

    public IslandShape Shape => _shape;

    /// <summary>Set before <see cref="ApplyTheme"/> or call it again after; the ears take the theme's background.</summary>
    public void SetShape(IslandShape shape, IdleLayout layout)
    {
        _shape = shape;
        _idleLayout = layout;
        bool edge = shape != IslandShape.Island;
        EarLeft.Visibility = EarRight.Visibility = edge ? Visibility.Visible : Visibility.Collapsed;
        double b = _theme.BorderWidth();
        // Flush with the screen edge: no border along the top.
        Pill.BorderThickness = edge ? new Thickness(b, 0, b, b) : new Thickness(b);
        Sheen.Visibility = edge ? Visibility.Collapsed : Visibility.Visible;
        _earSize = -1;
        ApplyEarFill();
        MinimalArrow.Foreground = Brush(_theme.TextColor);
        bool corners = layout == IdleLayout.Corners;
        IdleTimePanel.HorizontalAlignment = corners ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        IdleDate.Visibility = corners ? Visibility.Collapsed : Visibility.Visible;
        RenderBattery();
    }

    void ApplyEarFill()
    {
        // The ears take the pill's first colour (a gradient can't continue into them exactly).
        Color bg = WithOpacity(ParseColor(_theme.BackgroundColor), _theme.BackgroundOpacity / 100.0);
        _earFill = Brush(bg);
        EarLeft.Fill = EarRight.Fill = _earFill;
    }

    /// <summary>Corner radius and ears for this frame; called from <see cref="SetFrame"/>.</summary>
    void ShapeFrame(double w, double h, double radius)
    {
        double r = Math.Clamp(radius, 0, Math.Min(w, h) / 2);
        if (_shape == IslandShape.Island)
        {
            Pill.CornerRadius = new CornerRadius(r);
            return;
        }
        // Grows out of the top edge: square top, rounded bottom (up to the full height).
        r = Math.Clamp(radius, 0, Math.Min(w / 2, h));
        Pill.CornerRadius = new CornerRadius(0, 0, r, r);
        double ear = Math.Round(Math.Clamp(h * 0.4, 4, 12));
        if (ear != _earSize)
        {
            _earSize = ear;
            // A square with a quarter circle cut out: the concave curve that joins the screen edge.
            EarLeft.Data = Frozen(Geometry.Parse(FormattableString.Invariant($"M0,0 L{ear},0 L{ear},{ear} A{ear},{ear} 0 0 0 0,0 Z")));
            EarRight.Data = Frozen(Geometry.Parse(FormattableString.Invariant($"M{ear},0 L0,0 L0,{ear} A{ear},{ear} 0 0 1 {ear},0 Z")));
            EarLeft.Margin = new Thickness(-ear, 0, 0, 0);
            EarRight.Margin = new Thickness(0, 0, -ear, 0);
        }
    }

    // Corners layout: the battery on the right of the idle clock

    void RenderIdleBattery()
    {
        var b = _battery;
        bool show = _idleLayout == IdleLayout.Corners && b.HasBattery && b.Percent >= 0;
        IdleBattery.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            Brush status = b.Charging ? Green : _lowLevel > 0 ? Red : _text;
            IdleBatteryText.Text = $"{b.Percent}";
            IdleBatteryText.Foreground = status;
            IdleBatteryGlyph.Set(b.Percent / 100.0, b.Charging, BatteryFill(b, _lowLevel), _outline, _text, _cutout);
        }
    }

    /// <summary>True when the idle clock's right side shows the battery (so the weather and the status dot step aside).</summary>
    bool IdleBatteryShown => IdleBattery.Visibility == Visibility.Visible && _idleClock && !_compactMusicOn && !_focusShown;

    // Activities with a level, or a centered line

    readonly TranslateTransform _centerShift = new();
    readonly DispatcherTimer _typeTimer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    string _typeText = "";
    int _typed;

    void SetActivityExtras(IslandActivity a)
    {
        double s = _theme.FontScale;
        bool level = a.Level >= 0 && !a.Centered;
        ActivityTrack.Visibility = level ? Visibility.Visible : Visibility.Collapsed;
        if (level)
        {
            ActivityTrack.Background = Brush(WithOpacity(ParseColor(_theme.TextColor), 0.22));
            ActivityFill.Background = _text;
            ActivityFill.Width = Math.Round(ActivityTrack.Width * Math.Clamp(a.Level, 0, 1));
        }

        StopCenterAnimation();
        ActivityCenterHost.Visibility = a.Centered ? Visibility.Visible : Visibility.Collapsed;
        foreach (UIElement e in new UIElement[] { ActivityTitle, ActivityValue, ActivityGlyph, ActivityBattery })
        {
            e.Opacity = a.Centered ? 0 : 1;
        }
        if (!a.Centered)
        {
            return;
        }
        ActivityMark.Visibility = a.Mark ? Visibility.Visible : Visibility.Collapsed;
        ActivityMark.Background = _text;
        ActivityMarkPill.Background = _cutout;
        ActivityCenterText.FontSize = 14 * s;
        ActivityCenterText.Text = a.Title;
        ActivityCenterText.Foreground = a.TitleColors.Count switch
        {
            0 => _text,
            1 => Brush(Values.Valid(a.TitleColors[0], _theme.TextColor)),
            _ => Frozen(new LinearGradientBrush(ParseColor(Values.Valid(a.TitleColors[0], "#FFFFFF")), ParseColor(Values.Valid(a.TitleColors[1], "#FFFFFF")), 0)),
        };
        ActivityCenter.RenderTransform = _centerShift;
        StartCenterAnimation(a);
    }

    bool _reducedMotion;

    /// <summary>Under Reduced or Off motion, messages just fade (no sliding, typing, scrolling or pulsing).</summary>
    public void SetReducedMotion(bool reduced)
    {
        _reducedMotion = reduced;
        Dashboard.SetReducedMotion(reduced);
    }

    void StartCenterAnimation(IslandActivity a)
    {
        var kind = _reducedMotion ? MessageAnimation.Fade : a.Animation;
        switch (kind)
        {
            case MessageAnimation.Slide:
                _centerShift.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(-40, 0, TimeSpan.FromMilliseconds(520)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                break;
            case MessageAnimation.TypeOn:
                _typeText = a.Title;
                _typed = 0;
                ActivityCenterText.Text = "";
                _typeTimer.Tick -= OnTypeTick;
                _typeTimer.Tick += OnTypeTick;
                _typeTimer.Start();
                break;
            case MessageAnimation.Scroll:
                // Across the island and round again, for as long as the message shows.
                ActivityCenter.HorizontalAlignment = HorizontalAlignment.Left;
                ActivityCenter.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double width = ActivityCenter.DesiredSize.Width, room = ActivityContent.Width;
                _centerShift.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(room, -width, TimeSpan.FromSeconds((room + width) / 70)) { RepeatBehavior = RepeatBehavior.Forever });
                break;
            case MessageAnimation.Pulse:
                ActivityCenterText.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(1, 0.45, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
                break;
        }
    }

    void OnTypeTick(object? sender, EventArgs e)
    {
        _typed = Math.Min(_typeText.Length, _typed + 1);
        ActivityCenterText.Text = _typeText[.._typed];
        if (_typed >= _typeText.Length)
        {
            _typeTimer.Stop();
        }
    }

    /// <summary>Stops any running message animation (also when the activity ends: nothing animates unseen).</summary>
    public void StopCenterAnimation()
    {
        _typeTimer.Stop();
        _centerShift.BeginAnimation(TranslateTransform.XProperty, null);
        _centerShift.X = 0;
        ActivityCenterText.BeginAnimation(OpacityProperty, null);
        ActivityCenterText.Opacity = 1;
        ActivityCenter.HorizontalAlignment = HorizontalAlignment.Center;
    }
}
