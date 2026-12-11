using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The pages of the open island, in order. Music and System appear only while they have something to show.</summary>
public enum IslandPage { Music, Clock, System }

/// <summary>Pages, battery, activities and the system monitor page.</summary>
public partial class IslandView
{
    static readonly SolidColorBrush Green = Frozen(new SolidColorBrush(Color.FromRgb(0x34, 0xD6, 0x66)));
    static readonly SolidColorBrush Red = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)));
    static readonly SolidColorBrush Orange = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));
    static readonly SolidColorBrush Amber = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xBD, 0x1A)));

    bool _musicPage, _systemPage;
    bool _focusShown, _focusBreak;

    /// <summary>The focus countdown in the closed island ("18:38"), or null to hide it.</summary>
    public void SetCompactFocus(string? time, bool onBreak, bool running = true)
    {
        bool show = time is not null;
        CompactFocusTime.Text = time ?? "";
        FocusPauseButton.Content = running ? "" : "";
        FocusPauseButton.Foreground = _text;
        System.Windows.Automation.AutomationProperties.SetName(FocusPauseButton, running ? "Pause timer" : "Resume timer");
        if (show != _focusShown || onBreak != _focusBreak)
        {
            (_focusShown, _focusBreak) = (show, onBreak);
            CompactFocus.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            CompactMusic.Visibility = _compactMusicOn && !show ? Visibility.Visible : Visibility.Collapsed; // The timer has the stage.
            RenderCompactExtras();
            CompactFocusGlyph.Foreground = onBreak ? Green : Brush(_theme.AccentColor);
            RenderBattery(); // The battery dot makes room for it.
        }
    }
    bool _unread;
    bool _idleClock, _idleWeather;

    /// <summary>The idle closed island: time ("9:55 PM"), date and optional weather; time null for none (Minimal style).</summary>
    public void SetCompactClock(string? time, DateTime now, string? weatherGlyph, string? weatherTemp)
    {
        _idleClock = time is not null;
        var (digits, suffix) = Clock.Split(time ?? "");
        IdleTime.Text = digits;
        IdleSuffix.Text = suffix;
        IdleSuffix.Visibility = suffix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleDate.Text = now.ToString("ddd d", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);
        _idleWeather = weatherTemp is not null;
        IdleWeatherGlyph.Text = weatherGlyph ?? "";
        IdleWeatherTemp.Text = weatherTemp ?? "";
        RenderBattery(); // Corners: the battery sits where the weather would; ends with RenderCompactExtras.
    }

    /// <summary>Shows the unread-notification dot (hidden while music art or the timer takes the left side).</summary>
    public void SetUnread(bool unread)
    {
        _unread = unread;
        RenderCompactExtras();
    }

    void RenderCompactExtras()
    {
        // The idle clock: only when no music or timer has the pill. The battery status takes the weather's place on the right;
        // the unread dot pushes the date right.
        CompactClock.Visibility = _idleClock && !_compactMusicOn && !_focusShown ? Visibility.Visible : Visibility.Collapsed;
        IdleWeather.Visibility = _idleWeather && CompactBattery.Visibility != Visibility.Visible && !IdleBatteryShown ? Visibility.Visible : Visibility.Collapsed;
        // Corners puts the time on the left, where the dot sits: the time steps right instead of the date,
        // so the dot never lands on the digits.
        double dotRoom = _unread && !_focusShown ? 12 : 0;
        bool corners = _idleLayout == IdleLayout.Corners;
        IdleDate.Margin = new Thickness(corners ? 0 : dotRoom, 0, 0, 0);
        IdleTimePanel.Margin = new Thickness(corners ? dotRoom : 0, 0, 0, 0);
        // Beside nothing: on the left. With music: a badge on the art's top-right corner. The timer hides it.
        CompactUnread.Visibility = _unread && !_focusShown ? Visibility.Visible : Visibility.Collapsed;
        double h = _theme.CompactHeight;
        if (_compactMusicOn)
        {
            double art = Math.Max(12, h - 12), inset = (h - art) / 2 + 2;
            CompactUnread.VerticalAlignment = VerticalAlignment.Top;
            CompactUnread.Margin = new Thickness(inset + art - 4.5, (h - art) / 2 - 2.5, 0, 0);
        }
        else
        {
            CompactUnread.VerticalAlignment = VerticalAlignment.Center;
            CompactUnread.Margin = new Thickness(Math.Max(5, h / 2 - 3.5), 0, 0, 0);
        }
    }

    IslandPage _page = IslandPage.Clock;
    Brush _text = Brushes.White, _dim = Brushes.Gray, _outline = Brushes.Gray, _cutout = Brushes.Black;

    BatteryState _battery = BatteryState.None;
    bool _batteryInPanel;
    BatteryCompactStyle _batteryCompact;
    int _lowLevel;

    IslandActivity? _activity;
    double _charge = -1;

    /// <summary>Raised when the page changes; true when the user clicked a page dot.</summary>
    public event Action<bool>? PageChanged;

    public IslandPage Page => _page;

    /// <summary>Activities widen the closed island to fit their text.</summary>
    public static double ActivityWidth(IslandTheme t) => Math.Max(MusicCompactWidth(t), 290);

    public static double ActivityHeight(IslandTheme t) => Math.Max(t.CompactHeight, 36);

    /// <summary>
    /// The width the current activity needs to show its title and value in full, so a long one
    /// (the daily summary) can widen the island. 0 for centered and level activities: they keep the standard width.
    /// </summary>
    public double ActivityNeededWidth()
    {
        if (_activity is not { Centered: false, Level: < 0 })
        {
            return 0;
        }
        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        FrameworkElement icon = ActivityPicture.Visibility == Visibility.Visible ? ActivityPicture
            : ActivityGlyph.Visibility == Visibility.Visible ? ActivityGlyph : ActivityBattery;
        double width = 0;
        foreach (var e in new[] { icon, ActivityTitle, ActivityValue })
        {
            e.Measure(unlimited);
            width += e.DesiredSize.Width; // The title's margin included.
        }
        return width + 31 + 2;
    }

    /// <summary>The island's width while an activity shows; the content follows it.</summary>
    public void SetActivityWidth(double width) => ActivityContent.Width = Math.Max(0, width - 31);

    /// <summary>Next page for a wheel turn down, previous for up; wraps around.</summary>
    public void ScrollPage(int wheelDelta)
    {
        var pages = Pages();
        if (pages.Count > 1)
        {
            int i = pages.IndexOf(_page) + (wheelDelta < 0 ? 1 : -1);
            ShowPage(pages[(i + pages.Count) % pages.Count], byClick: false);
        }
    }

    void ApplyStatusTheme(IslandTheme t)
    {
        double s = t.FontScale;
        _text = Brush(t.TextColor);
        _dim = Brush(WithOpacity(ParseColor(t.TextColor), 0.35));
        _outline = Brush(WithOpacity(ParseColor(t.TextColor), 0.45));
        _cutout = Brush(ParseColor(t.BackgroundColor) with { A = 255 });
        var secondary = Brush(t.SecondaryTextColor);

        foreach (var label in new[] { CpuLabel, MemLabel, GpuLabel, DiskLabel, DownLabel, UpLabel })
        {
            label.FontSize = 11 * s;
            label.Foreground = secondary;
        }
        foreach (var value in new[] { CpuText, MemText, GpuText, DiskText, DownText, UpText })
        {
            value.FontSize = 18 * s;
            value.Foreground = _text;
        }
        BatteryPercentText.FontSize = 15 * s;
        BatteryPercentText.Foreground = _text;
        BatteryStatusText.FontSize = 12 * s;
        BatteryStatusText.Foreground = secondary;
        BatteryPercentSmall.FontSize = 12 * s;
        CompactBattery.Margin = new Thickness(0, 0, Math.Max(4, t.CompactHeight / 2.0 - 6.5), 0);

        ActivityContent.Margin = new Thickness(15, 0, 0, 0);
        ActivityContent.Width = ActivityWidth(t) - 31;
        ActivityTitle.FontSize = ActivityValue.FontSize = 13 * s;
        ActivityTitle.Foreground = _text;

        ShowPage(_page, byClick: false); // Dot colors.
        RenderBattery();
        if (_activity is not null)
        {
            SetActivity(_activity);
        }
    }

    // Pages

    List<IslandPage> Pages()
    {
        var pages = new List<IslandPage>(3);
        if (_musicPage)
        {
            pages.Add(IslandPage.Music);
        }
        pages.Add(IslandPage.Clock);
        if (_systemPage)
        {
            pages.Add(IslandPage.System);
        }
        return pages;
    }

    void SetMusicPage(bool on)
    {
        if (on == _musicPage)
        {
            return;
        }
        _musicPage = on;
        ShowPage(on ? IslandPage.Music : _page, byClick: false); // New music takes the stage.
        RenderBattery(); // The compact dot makes room for the music bars.
    }

    public void SetSystemPage(bool on)
    {
        if (on != _systemPage)
        {
            _systemPage = on;
            ShowPage(_page, byClick: false);
        }
    }

    /// <summary>Switches page; an unavailable page falls back to the first one.</summary>
    public void ShowPage(IslandPage page, bool byClick)
    {
        var pages = Pages();
        if (!pages.Contains(page))
        {
            page = pages[0];
        }
        bool changed = page != _page;
        _page = page;
        MusicPanel.Visibility = page == IslandPage.Music ? Visibility.Visible : Visibility.Collapsed;
        ClockPanel.Visibility = page == IslandPage.Clock ? Visibility.Visible : Visibility.Collapsed;
        SystemPanel.Visibility = page == IslandPage.System ? Visibility.Visible : Visibility.Collapsed;
        if (page != IslandPage.Music)
        {
            _seeking = false;
        }

        PageDots.Children.Clear();
        if (pages.Count > 1)
        {
            foreach (var p in pages)
            {
                var dot = new Button { Style = (Style)Resources["PageDot"], Foreground = p == page ? _text : _dim };
                AutomationProperties.SetName(dot, $"{p} page");
                dot.Click += (_, _) => ShowPage(p, byClick: true);
                PageDots.Children.Add(dot);
            }
        }
        if (changed || byClick)
        {
            PageChanged?.Invoke(byClick);
        }
    }

    // Dashboard

    bool _dashboardMusic;

    /// <summary>
    /// The dashboard's Music page: the island's own player is shown centered in the
    /// dashboard's page area instead of being built twice.
    /// </summary>
    public bool DashboardMusic
    {
        get => _dashboardMusic;
        set
        {
            _dashboardMusic = value;
            PageDots.Visibility = value ? Visibility.Collapsed : Visibility.Visible; // The dock switches pages there.
            if (value)
            {
                ShowPage(IslandPage.Music, byClick: false);
            }
            const double top = 46, area = DashboardView.DashHeight - top - 52; // Below the header, above the dock.
            ExpandedContent.Margin = value
                ? new Thickness(Math.Max(0, (DashboardView.DashWidth - _theme.ExpandedWidth) / 2), top + Math.Max(0, (area - _theme.ExpandedHeight) / 2), 0, 0)
                : new Thickness(0);
        }
    }

    /// <summary>Green while charging or plugged in, red when low, amber in battery saver.</summary>
    internal Brush BatteryFill(BatteryState b, int lowLevel) =>
        b.Charging || b.AcOnline ? Green : lowLevel > 0 ? Red : b.Saver ? Amber : _text;

    // Battery

    /// <summary><paramref name="lowLevel"/>: 0 fine, 1 low, 2 critical (see <see cref="BatteryState.LowLevel"/>).</summary>
    public void SetBattery(BatteryState battery, bool inPanel, BatteryCompactStyle compact, int lowLevel)
    {
        (_battery, _batteryInPanel, _batteryCompact, _lowLevel) = (battery, inPanel, compact, lowLevel);
        RenderBattery();
    }

    void RenderBattery()
    {
        var b = _battery;
        BatteryPanel.Visibility = _batteryInPanel && b.HasBattery ? Visibility.Visible : Visibility.Collapsed;
        if (b.HasBattery)
        {
            Brush fill = BatteryFill(b, _lowLevel);
            PanelBattery.Set(b.Percent >= 0 ? b.Percent / 100.0 : 1, b.Charging, fill, _outline, _text, _cutout);
            BatteryPercentText.Text = b.Percent >= 0 ? $"{b.Percent}%" : "";
            BatteryStatusText.Text = b.StatusText;
        }

        // The closed island shows only what needs attention: charging, or low.
        Brush? status = !b.HasBattery ? null : b.Charging ? Green : _lowLevel > 0 ? Red : null;
        RenderIdleBattery();
        bool show = status is not null && _batteryCompact != BatteryCompactStyle.Off && !_musicPage && !_focusShown && !IdleBatteryShown
                    && (_batteryCompact == BatteryCompactStyle.Dot || b.Percent >= 0);
        CompactBattery.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            bool dot = _batteryCompact == BatteryCompactStyle.Dot;
            BatteryDot.Visibility = BatteryHalo.Visibility = dot ? Visibility.Visible : Visibility.Collapsed;
            BatteryPercentSmall.Visibility = dot ? Visibility.Collapsed : Visibility.Visible;
            BatteryDot.Fill = status;
            BatteryHalo.Fill = status;
            BatteryHalo.Opacity = 0.25;
            BatteryPercentSmall.Foreground = status;
            BatteryPercentSmall.Text = $"{b.Percent}%";
        }
        RenderCompactExtras();
    }

    // Activities

    public void SetActivity(IslandActivity activity)
    {
        _activity = activity;
        ActivityTitle.Text = activity.Title;
        ActivityValue.Text = activity.Value;
        ActivityValue.Foreground = ToneBrush(activity.Tone);
        bool picture = activity.ImagePath.Length > 0 && activity.ImagePath == _thumbnailPath && _thumbnail is not null;
        ActivityPictureBrush.ImageSource = picture ? _thumbnail : null;
        ActivityPicture.Visibility = picture ? Visibility.Visible : Visibility.Collapsed;
        bool glyph = !picture && activity.Glyph.Length > 0; // The glyph stands in when the picture couldn't be read.
        ActivityGlyph.Text = activity.Glyph;
        ActivityGlyph.Foreground = ToneBrush(activity.Tone);
        ActivityGlyph.Visibility = glyph ? Visibility.Visible : Visibility.Collapsed;
        ActivityBattery.Visibility = glyph || picture ? Visibility.Collapsed : Visibility.Visible;
        SetActivityExtras(activity);
        _charge = -1;
        SetActivityCharge(1);
    }

    string? _thumbnailPath;
    ImageSource? _thumbnail;

    /// <summary>The picture for an activity with this <see cref="IslandActivity.ImagePath"/>, made ahead (it takes a moment to read).</summary>
    public void SetThumbnail(string path, ImageSource? thumbnail)
    {
        _thumbnailPath = path;
        _thumbnail = thumbnail;
    }

    /// <summary>0..1 while the charging effect fills the icon; 1 otherwise. Redraws only when it changes.</summary>
    void SetActivityCharge(double charge)
    {
        if (_activity is not { } a || charge == _charge)
        {
            return;
        }
        _charge = charge;
        double level = a.Percent >= 0 ? a.Percent / 100.0 : 1;
        ActivityBattery.Set(level * Math.Clamp(charge, 0, 1), a.Charging, ToneBrush(a.Tone), _outline, _text, _cutout);
    }

    Brush ToneBrush(ActivityTone tone) => tone switch
    {
        ActivityTone.Good => Green,
        ActivityTone.Bad => Red,
        ActivityTone.Caution => Orange,
        _ => _text,
    };

    // System monitor

    public void SetStats(SystemSample s)
    {
        CpuText.Text = SystemStats.FormatPercent(s.Cpu);
        MemText.Text = SystemStats.FormatPercent(s.Memory);
        MemLabel.Text = s.MemoryTotalGb > 0 ? $"Memory · {s.MemoryUsedGb:0.0} GB" : "Memory";
        GpuText.Text = SystemStats.FormatPercent(s.Gpu);
        DiskText.Text = SystemStats.FormatPercent(s.Disk);
        DownText.Text = SystemStats.FormatRate(s.DownBytesPerSecond);
        UpText.Text = SystemStats.FormatRate(s.UpBytesPerSecond);
    }
}
