using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// Draws the island for a theme at a given size. It has no behavior: the
/// island window animates it, and the settings preview shows it at rest.
/// </summary>
public partial class IslandView : UserControl
{
    IslandTheme _theme = new();
    SoftShadow? _shadow, _glow;
    readonly ScaleTransform _contentZoom = new();

    public IslandView()
    {
        InitializeComponent();
        // Expanded content zooms in from the top edge as the island opens.
        ExpandedContent.RenderTransformOrigin = new Point(0.5, 0);
        ExpandedContent.RenderTransform = _contentZoom;
        SeekArea.MouseLeftButtonDown += OnSeekDown;
        SeekArea.MouseMove += (_, e) =>
        {
            if (_seeking)
            {
                PreviewSeek(e);
            }
        };
        SeekArea.MouseLeftButtonUp += OnSeekUp;
        SeekArea.LostMouseCapture += (_, _) => _seeking = false; // Cancelled (e.g. Alt+Tab).
    }

    public void ApplyTheme(IslandTheme theme)
    {
        _theme = theme;
        double opacity = theme.BackgroundOpacity / 100.0;
        Color bg = WithOpacity(ParseColor(theme.BackgroundColor), opacity);
        Brush background = theme.GradientEnabled
            ? new LinearGradientBrush(bg, WithOpacity(ParseColor(theme.GradientColor), opacity), theme.GradientAngle)
            : new SolidColorBrush(bg);
        background.Freeze();
        Pill.Background = background;
        Pill.BorderBrush = Rim(theme);
        Sheen.Background = SheenBrush(theme.GlassSheen);
        Pill.BorderThickness = new Thickness(theme.BorderWidth());

        // Rounding at rest in the closed island (the slices must fit its height); the blur hides the difference when open.
        double rest = Math.Min(theme.CompactCornerRadius, theme.CompactHeight / 2.0);
        _shadow ??= new SoftShadow(ShadowCanvas);
        _glow ??= new SoftShadow(GlowCanvas);
        bool shadow = theme.ShadowEnabled && theme.ShadowOpacity > 0 && theme.ShadowBlur > 0;
        // As strong as the old effect, which took its strength from the see-through background.
        _shadow.Build(shadow ? Color.FromArgb((byte)Math.Round(255 * theme.ShadowOpacity / 100.0 * opacity), 0, 0, 0) : null, theme.ShadowBlur, theme.ShadowBlur / 4.0, rest);
        if (!double.IsNaN(Pill.Width))
        {
            _shadow.Fit(Pill.Width, Pill.Height, Pill.CornerRadius.BottomLeft);
        }
        ApplyLight();

        FontFamily = new FontFamily($"{theme.FontFamily}, Segoe UI");
        GreetingText.FontSize = 13 * theme.FontScale;
        DateText.FontSize = 13 * theme.FontScale;
        TimeText.FontSize = 44 * theme.FontScale;
        TimeText.Margin = new Thickness(0, -2 * theme.FontScale, 0, -4 * theme.FontScale);
        GreetingText.Foreground = Brush(theme.AccentColor);
        TimeText.Foreground = Brush(theme.TextColor);
        DateText.Foreground = Brush(theme.SecondaryTextColor);
        ClockPanel.Margin = new Thickness(theme.Padding, 0, theme.Padding, 0);
        SystemPanel.Margin = new Thickness(theme.Padding, 8, theme.Padding, 0);
        ExpandedContent.Width = theme.ExpandedWidth;
        ExpandedContent.Height = theme.ExpandedHeight;
        ApplyMusicTheme(theme);
        ApplyStatusTheme(theme);
        Dashboard.ApplyTheme(theme);
        DashboardMusic = _dashboardMusic; // Re-center the player for the new sizes.
        SetShape(_shape, _idleLayout); // Border sides and ear colour follow the theme.
    }

    /// <summary>The coloured light of themes that have one: the glow around the island and the gloss in its corner.</summary>
    void ApplyLight()
    {
        ApplyGloss(Gloss, _theme, _artColor);
        double rest = Math.Min(_theme.CompactCornerRadius, _theme.CompactHeight / 2.0);
        _glow!.Build(_theme.GlowEnabled ? WithOpacity(ParseColor(_artColor ?? _theme.GlowColor), 0.9) : null, _theme.GlowSize, 0, rest);
        if (!double.IsNaN(Pill.Width))
        {
            _glow.Fit(Pill.Width, Pill.Height, Pill.CornerRadius.BottomLeft);
        }
    }

    string? _artColor;

    /// <summary>
    /// The playing song's colour (<see cref="ArtColor"/>) for the bars, the progress bar, the light and the
    /// dashboard's Music page; null for the theme's own colours.
    /// </summary>
    public void SetArtColor(string? hex)
    {
        if (hex == _artColor)
        {
            return;
        }
        _artColor = hex;
        ApplyLight();
        ApplyBarColor();
        ApplyTrackColor();
        Dashboard.SetArtColor(hex);
    }

    void ApplyTrackColor() =>
        TrackFill.Background = Brush(_artColor is { } art ? ArtColor.Readable(art, _theme.BackgroundColor) : _theme.TextColor);

    /// <summary>The border, brighter along the top edge when the theme has a glass sheen.</summary>
    static Brush Rim(IslandTheme t)
    {
        Color border = ParseColor(t.BorderColor);
        if (t.GlassSheen == 0)
        {
            return Frozen(new SolidColorBrush(border));
        }
        // The top of the rim catches light: toward white, more opaque.
        var top = Color.FromArgb((byte)Math.Min(255, border.A + t.GlassSheen * 0.9),
            (byte)(border.R + (255 - border.R) * 0.8), (byte)(border.G + (255 - border.G) * 0.8), (byte)(border.B + (255 - border.B) * 0.8));
        return Frozen(new LinearGradientBrush(top, border, 90));
    }

    /// <summary>
    /// The gloss layer: the accent glowing in from the top-left corner (as in Loop, where glass sits
    /// over a coloured light) and a hairline rim, bright at the top-left and fading round the edge.
    /// Nothing is drawn at 0. <paramref name="color"/> lights it in another colour than the accent.
    /// </summary>
    static void ApplyGloss(Border layer, IslandTheme t, string? color)
    {
        if (t.GlossLight == 0)
        {
            layer.Background = null;
            layer.BorderBrush = null;
            layer.BorderThickness = new Thickness(0);
            return;
        }
        double k = t.GlossLight / 100.0;
        Color accent = ParseColor(color ?? t.AccentColor) with { A = 255 };
        var light = new RadialGradientBrush
        {
            Center = new Point(0.12, -0.15),
            GradientOrigin = new Point(0.12, -0.15),
            RadiusX = 0.95,
            RadiusY = 1.6,
            GradientStops =
            {
                new(WithOpacity(accent, 0.5 * k), 0),
                new(WithOpacity(accent, 0.16 * k), 0.45),
                new(WithOpacity(accent, 0), 1),
            },
        };
        layer.Background = Frozen(light);
        var rim = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new(Color.FromArgb((byte)Math.Round(255 * 0.55 * k), 255, 255, 255), 0),
                new(Color.FromArgb((byte)Math.Round(255 * 0.14 * k), 255, 255, 255), 0.5),
                new(Color.FromArgb((byte)Math.Round(255 * 0.06 * k), 255, 255, 255), 1),
            },
        };
        layer.BorderBrush = Frozen(rim);
        layer.BorderThickness = new Thickness(1);
    }

    /// <summary>White fading out by the middle; null (nothing drawn) at 0.</summary>
    public static Brush? SheenBrush(int sheen)
    {
        if (sheen == 0)
        {
            return null;
        }
        var light = Color.FromArgb((byte)Math.Round(sheen * 0.42), 255, 255, 255); // 100 = 16 % white.
        return Frozen(new LinearGradientBrush(new GradientStopCollection { new(light, 0), new(light with { A = 0 }, 0.55) }, 90));
    }

    // Music

    /// <summary>Raised when the user clicks or drags the progress bar, with the chosen point (0..1).</summary>
    public event Action<double>? SeekRequested;

    bool _canSeek, _seeking;
    double _seekFraction;

    /// <summary>The compact island widens while music plays, to make room for the art and the bars.</summary>
    public static double MusicCompactWidth(IslandTheme t) => t.CompactWidth + Math.Round(t.CompactHeight * 1.7);

    void ApplyMusicTheme(IslandTheme t)
    {
        double s = t.FontScale;
        double art = Math.Max(12, t.CompactHeight - 12);
        ArtSmall.Width = ArtSmall.Height = art;
        double inset = (t.CompactHeight - art) / 2 + 2;
        CompactMusic.Margin = new Thickness(inset, 0, inset + 2, 0);
        CompactFocus.Margin = new Thickness(t.CompactHeight / 2.0, 0, Math.Max(4, (t.CompactHeight - 24) / 2.0), 0);
        CompactClock.Margin = new Thickness(t.CompactHeight / 2.0 - 2, 0, t.CompactHeight / 2.0 - 2, 0);
        CompactUnread.Fill = Brush(t.AccentColor);
        RenderCompactExtras();
        CompactFocusGlyph.FontSize = 13 * s;
        CompactFocusTime.FontSize = 12.5 * s;
        IdleTime.FontSize = 17.5 * s;
        IdleSuffix.FontSize = IdleDate.FontSize = 10.5 * s;
        IdleWeatherGlyph.FontSize = 12 * s;
        IdleWeatherTemp.FontSize = 11.5 * s;
        CompactTitle.FontSize = 12 * s;
        // Title between the art and the four bars (4 x 6 px), with even gaps.
        CompactTitle.Margin = new Thickness(art + 8, 0, 4 * 6 + 8, 0);
        MusicPanel.Margin = new Thickness(t.Padding * 0.75, 14, t.Padding * 0.75, 10);
        TitleText.FontSize = 15 * s;
        ArtistText.FontSize = 13 * s;
        ElapsedText.FontSize = RemainingText.FontSize = 11 * s;

        var text = Brush(t.TextColor);
        var secondary = Brush(t.SecondaryTextColor);
        var accent = Brush(t.AccentColor);
        TitleText.Foreground = text;
        ArtistText.Foreground = ElapsedText.Foreground = RemainingText.Foreground = secondary;
        ArtSmallGlyph.Foreground = ArtLargeGlyph.Foreground = secondary;
        CompactFocusTime.Foreground = text;
        IdleTime.Foreground = IdleSuffix.Foreground = IdleWeatherGlyph.Foreground = IdleWeatherTemp.Foreground = CompactTitle.Foreground = text;
        IdleDate.Foreground = accent;
        IdleWeather.Opacity = 0.85;
        CompactFocusGlyph.Foreground = _focusBreak ? Green : accent;
        PreviousButton.Foreground = PlayButton.Foreground = NextButton.Foreground = text;
        ApplyTrackColor();
        Track.Background = Brush(WithOpacity(ParseColor(t.TextColor), 0.22));
        _artPlaceholder = Brush(WithOpacity(ParseColor(t.TextColor), 0.14));
        ApplyBarColor();
        SetArt(_art);
    }

    bool _compactMusicOn;
    Brush? _artPlaceholder;
    ImageSource? _art;
    (string Title, string Artist)? _song;

    /// <summary>
    /// Shows a track, or the clock again when <paramref name="music"/> is null. From one song to the next,
    /// the title slides in and the picture cross-fades (it often arrives a moment after the title).
    /// </summary>
    public void SetMusic(IslandX.Services.MediaInfo? music, ImageSource? art)
    {
        bool on = music is not null;
        bool move = _song is not null && IsVisible && !_reducedMotion; // Not when music first appears: the island itself moves then.
        (string, string)? song = music is null ? null : (music.Title, music.Artist);
        bool newSong = move && song is not null && song != _song;
        _song = song;
        _compactMusicOn = on;
        CompactMusic.Visibility = on && !_focusShown ? Visibility.Visible : Visibility.Collapsed;
        RenderCompactExtras();
        SetMusicPage(on);
        if (music is null)
        {
            _seeking = false;
            return;
        }
        TitleText.Text = music.Title.Length > 0 ? music.Title : "Unknown title";
        // "Slow Monsoon · Ira Vale": the artist dimmer, after the title.
        CompactTitle.Inlines.Clear();
        CompactTitle.Inlines.Add(new System.Windows.Documents.Run(TitleText.Text));
        if (music.Artist.Length > 0)
        {
            CompactTitle.Inlines.Add(new System.Windows.Documents.Run(" · " + music.Artist)
            {
                Foreground = Brush(_theme.SecondaryTextColor),
                FontWeight = FontWeights.Normal,
            });
        }
        ArtistText.Text = string.Join(" · ", new[] { music.Artist, music.AppName }.Where(x => x.Length > 0));
        if (!ReferenceEquals(art, _art))
        {
            SetArt(art, fade: move); // Only on a new picture: a new brush redraws the island.
        }
        if (newSong)
        {
            Motion.NewSong(TitleText, ArtistText, CompactTitle);
        }
        PlayButton.Content = music.IsPlaying ? "" : "";
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, music.IsPlaying ? "Pause" : "Play");
        PlayButton.IsEnabled = music.CanPlayPause;
        PreviousButton.IsEnabled = music.CanPrevious;
        NextButton.IsEnabled = music.CanNext;
        _canSeek = music.CanSeek;
        SeekArea.Cursor = _canSeek ? System.Windows.Input.Cursors.Hand : null;
    }

    void SetArt(ImageSource? art, bool fade = false)
    {
        _art = art;
        Brush? image = null;
        if (art is not null)
        {
            image = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            image.Freeze();
        }
        Motion.ShowPicture(ArtSmall, image ?? _artPlaceholder!, fade);
        Motion.ShowPicture(ArtLarge, image ?? _artPlaceholder!, fade);
        ArtSmallGlyph.Visibility = ArtLargeGlyph.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Elapsed and remaining time and the bar. Ignored while the user drags the bar.</summary>
    public void SetProgress(TimeSpan position, TimeSpan duration)
    {
        if (!_seeking)
        {
            ShowPosition(duration > TimeSpan.Zero ? position / duration : 0, position, duration);
        }
    }

    void ShowPosition(double fraction, TimeSpan position, TimeSpan duration)
    {
        fraction = Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1);
        PlayedColumn.Width = new GridLength(fraction, GridUnitType.Star);
        RestColumn.Width = new GridLength(1 - fraction, GridUnitType.Star);
        ElapsedText.Text = IslandX.Core.MediaTimeline.Format(position);
        RemainingText.Text = duration > TimeSpan.Zero ? "-" + IslandX.Core.MediaTimeline.Format(duration - position) : "";
    }

    /// <summary>Bar heights, 0..1 each (4 values).</summary>
    /// <summary>Moves only the bars on screen (small when closed, large when open).</summary>
    public void SetLevels(double[] levels, bool expanded)
    {
        if (expanded)
        {
            SetBars(BarsLarge, levels, 20);
        }
        else
        {
            SetBars(BarsSmall, levels, Math.Max(6, _theme.CompactHeight * 0.42));
        }
    }

    static void SetBars(Panel bars, double[] levels, double max)
    {
        for (int i = 0; i < bars.Children.Count && i < levels.Length; i++)
        {
            // Whole pixels: an unchanged height costs no redraw of the layered window (quiet passages, pauses).
            double h = Math.Round(3 + Math.Clamp(levels[i], 0, 1) * (max - 3));
            var bar = (Border)bars.Children[i];
            if (bar.Height != h)
            {
                bar.Height = h;
            }
        }
    }

    void OnSeekDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_canSeek)
        {
            return;
        }
        e.Handled = true;
        _seeking = SeekArea.CaptureMouse();
        PreviewSeek(e);
    }

    void PreviewSeek(System.Windows.Input.MouseEventArgs e)
    {
        _seekFraction = Math.Clamp(e.GetPosition(Track).X / Math.Max(1, Track.ActualWidth), 0, 1);
        PlayedColumn.Width = new GridLength(_seekFraction, GridUnitType.Star);
        RestColumn.Width = new GridLength(1 - _seekFraction, GridUnitType.Star);
    }

    void OnSeekUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true; // A click on the bar must not close the island.
        if (_seeking)
        {
            _seeking = false;
            SeekArea.ReleaseMouseCapture();
            SeekRequested?.Invoke(_seekFraction);
        }
    }

    bool _contentOpen, _previewTakesMouse = true;

    /// <summary>Off, every click on the open panel is one on the island itself, also on its buttons.</summary>
    public bool PreviewTakesMouse
    {
        set
        {
            _previewTakesMouse = value;
            ExpandedContent.IsHitTestVisible = _contentOpen && value;
        }
    }

    bool _dashboardOpen;

    /// <summary>
    /// The open dashboard is there from the first moment, before it begins to fade in: only what is visible can have
    /// the keyboard, and what is typed before that would be lost.
    /// </summary>
    public bool DashboardOpen
    {
        set
        {
            _dashboardOpen = value;
            if (value)
            {
                Dashboard.Visibility = Visibility.Visible;
            }
        }
    }

    /// <summary>
    /// Sets the current size, corner radius and how open the island is (0 = compact, 1 = expanded).
    /// <paramref name="zoom"/> is how much smaller the content starts (0 = no zoom, 0.12 = starts at 88 %).
    /// Called every animation frame, so it only sets values.
    /// </summary>
    /// <paramref name="activity"/> is how far an activity has faded in (0..1); <paramref name="charge"/> how far its battery icon has filled.
    /// <paramref name="dashboard"/> is how far the dashboard has faded in (0..1).
    public void SetFrame(double width, double height, double radius, double openness, double zoom = 0, double activity = 0, double charge = 1, double dashboard = 0)
    {
        double w = Math.Max(1, width), h = Math.Max(1, height);
        Pill.Width = w;
        Pill.Height = h;
        ShapeFrame(w, h, radius);
        double corner = Pill.CornerRadius.BottomLeft; // As ShapeFrame just set it (the notch has a square top).
        _shadow?.Fit(w, h, corner);
        _glow?.Fit(w, h, corner);
        double f = Math.Clamp(openness, 0, 1);
        double d = Math.Clamp(dashboard, 0, 1);
        // On the dashboard's Music page the small player shows through, inside the dashboard.
        bool player = DashboardMusic && d > 0;
        ExpandedContent.Opacity = f * f * (player ? 1 : (1 - d) * (1 - d)); // Text appears once the island has mostly opened.
        _contentOpen = f > 0.9 && (d < 0.1 || player); // Media buttons work once it is open.
        ExpandedContent.IsHitTestVisible = _contentOpen && _previewTakesMouse;
        Dashboard.Opacity = d * d;
        Dashboard.IsHitTestVisible = d > 0.9;
        Dashboard.Visibility = _dashboardOpen || d > 0.002 ? Visibility.Visible : Visibility.Collapsed;
        double a = Math.Clamp(activity, 0, 1);
        // Line at rest is a bare bar: its content fades in as it grows (music, timer).
        double rest = BareAtRest(h) ? 0 : 1;
        MinimalArrow.Opacity = _minimal && BareAtRest(h) ? 0.8 * (1 - f) * (1 - a) : 0;
        EdgeFrame(w, h);
        CompactMusic.Opacity = CompactBattery.Opacity = CompactFocus.Opacity = CompactUnread.Opacity = CompactClock.Opacity = (1 - f) * (1 - f) * (1 - a) * (1 - a) * rest;
        ActivityContent.Opacity = a * a * (1 - f);
        SetActivityCharge(charge);
        double scale = 1 - zoom * (1 - f);
        _contentZoom.ScaleX = scale;
        _contentZoom.ScaleY = scale;
    }

    /// <summary>Shows the island at rest, compact or expanded (for previews).</summary>
    public void ShowAtRest(bool expanded)
    {
        if (expanded)
        {
            UpdateClock(DateTime.Now, ClockFormat.Windows); // Settings preview.
            SetFrame(_theme.ExpandedWidth, _theme.ExpandedHeight, _theme.ExpandedCornerRadius, 1);
        }
        else
        {
            SetFrame(_idleClock ? MusicCompactWidth(_theme) : _theme.CompactWidth, _theme.CompactHeight, _theme.CompactCornerRadius, 0);
        }
    }

    public void UpdateClock(DateTime now, ClockFormat format)
    {
        var culture = CultureInfo.CurrentCulture; // Includes the user's Windows 12/24-hour choice.
        TimeText.Text = Clock.Time(now, format, culture);
        DateText.Text = now.ToString("dddd, d MMMM", culture);
        GreetingText.Text = now.Hour switch
        {
            < 5 => "Good night",
            < 12 => "Good morning",
            < 17 => "Good afternoon",
            < 22 => "Good evening",
            _ => "Good night",
        };
    }

    /// <summary>The theme's colors are validated by IslandTheme.Normalize before they get here.</summary>
    public static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    static SolidColorBrush Brush(string hex) => Brush(ParseColor(hex));

    static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    static Color WithOpacity(Color c, double opacity) => Color.FromArgb((byte)Math.Round(c.A * opacity), c.R, c.G, c.B);

    static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
