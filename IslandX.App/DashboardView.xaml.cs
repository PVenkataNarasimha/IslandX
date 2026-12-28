using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IslandX.App.Controls;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>Dashboard pages, each with an icon in the dock.</summary>
public enum DashPage { Home, Music, Focus, ScreenTime, Clipboard, Notes, System, Controls, Calendar, Notifications, Message, Weather, Units, Search }

/// <summary>
/// The dashboard a click on the island opens. It only draws and reports
/// clicks; the island window owns the data and the behaviour.
/// </summary>
public partial class DashboardView : UserControl
{
    public const double DashWidth = 720, DashHeight = 456, DashRadius = 36;

    /// <summary>The dock: every page as an icon (its name is the tooltip), always in the same places.</summary>
    static readonly (DashPage Page, string Glyph, string Name)[] DockItems =
    [
        (DashPage.Home, "", "Home"),
        (DashPage.Music, "", "Music"),
        (DashPage.Controls, "", "Controls"),
        (DashPage.Calendar, "", "Calendar"),
        (DashPage.Notifications, "", "Alerts"),
        (DashPage.Focus, "", "Focus"),
        (DashPage.ScreenTime, "", "Screen time"),
        (DashPage.Clipboard, "", "Clipboard"),
        (DashPage.Notes, "", "Notes"),
        (DashPage.System, "", "System"),
        (DashPage.Weather, "", "Weather"),
        (DashPage.Units, "", "Units"),
        (DashPage.Message, "", "Message"),
        (DashPage.Search, "\uE721", "Search"),
    ];

    /// <summary>The dock's last button: Windows Settings (a laptop), not IslandX's (the gear in the header).</summary>
    const string WindowsSettingsGlyph = "\uE7F8";

    Button? _windowsSettings;

    static string Title(DashPage page) => DockItems.First(d => d.Page == page).Name;

    readonly Dictionary<DashPage, Button> _dock = [];
    readonly Ring[] _sysRings = new Ring[4];
    readonly TextBlock[] _sysRingTexts = new TextBlock[4];
    readonly TextBlock[] _sysDetails = new TextBlock[4];
    Brush _text = Brushes.White, _secondary = Brushes.Gray, _hover = Brushes.DimGray, _track = Brushes.DimGray, _back = Brushes.Black;
    bool _musicAvailable, _loadingNote;
    Note? _editing;

    public event Action<DashPage>? PageChanged;
    public event Action? CloseRequested, SettingsRequested, MediaPlayPause;
    public event Action? FocusPlayPause, FocusReset, FocusSkip;
    public event Action<FocusMode>? FocusModeChosen;
    public event Action? ClipboardTurnOn, ClipboardClear;
    public event Action<ClipboardItem>? ClipboardCopy, ClipboardDelete, ClipboardPin;
    public event Action? NoteNew;
    public event Action<Note>? NoteDelete;

    /// <summary>The text of a note changed in the editor.</summary>
    public event Action<Note, string>? NoteEdited;

    public DashPage Page { get; private set; } = DashPage.Home;

    public DashboardView()
    {
        InitializeComponent();
        Width = DashWidth;
        Height = DashHeight;

        foreach (var (page, glyph, name) in DockItems)
        {
            var b = DockButton(glyph, name);
            b.Click += (_, _) => ShowPage(page);
            _dock[page] = b;
            DockBar.Children.Add(b);
        }
        _windowsSettings = DockButton(WindowsSettingsGlyph, "Windows Settings");
        _windowsSettings.Click += (_, _) => SettingsLinkClicked?.Invoke("ms-settings:");
        DockBar.Children.Add(_windowsSettings);
        InitMotion();
        InitMusicPage();

        ScreenTile.Click += (_, _) => ShowPage(DashPage.ScreenTime);
        SystemTile.Click += (_, _) => ShowPage(DashPage.System);
        ThirdTile.Click += (_, _) =>
        {
            if (NowPlayingContent.Visibility == Visibility.Visible && _musicAvailable)
            {
                ShowPage(DashPage.Music);
            }
        };
        FocusTile.Click += (_, _) => ShowPage(DashPage.Focus);
        ClipTile.Click += (_, _) => ShowPage(DashPage.Clipboard);
        NotesTile.Click += (_, _) => ShowPage(DashPage.Notes);

        // Buttons inside a tile: handled, so the tile itself doesn't also open its page.
        Inner(NowPlayButton, () => MediaPlayPause?.Invoke());
        Inner(FocusPlayButton, () => FocusPlayPause?.Invoke());
        Inner(ClipTileOnButton, () => ClipboardTurnOn?.Invoke());
        Inner(NoteAddButton, () => NoteNew?.Invoke());

        CloseButton.Click += (_, _) => CloseRequested?.Invoke();
        SettingsButton.Click += (_, _) => SettingsRequested?.Invoke();
        FocusPagePlay.Click += (_, _) => FocusPlayPause?.Invoke();
        FocusResetButton.Click += (_, _) => FocusReset?.Invoke();
        FocusSkipButton.Click += (_, _) => FocusSkip?.Invoke();
        foreach (Button b in FocusModes.Children)
        {
            b.Click += (_, _) => FocusModeChosen?.Invoke(Enum.Parse<FocusMode>((string)b.Tag));
        }
        ClipPageOnButton.Click += (_, _) => ClipboardTurnOn?.Invoke();
        ClipClearButton.Click += (_, _) => ClipboardClear?.Invoke();
        NoteNewButton.Click += (_, _) => NoteNew?.Invoke();
        NoteDeleteButton.Click += (_, _) =>
        {
            if (_editing is not null)
            {
                NoteDelete?.Invoke(_editing);
            }
        };
        NoteEditor.TextChanged += (_, _) =>
        {
            if (!_loadingNote && _editing is not null)
            {
                NoteEdited?.Invoke(_editing, NoteEditor.Text);
            }
        };

        for (int i = 0; i < 8; i++)
        {
            ScreenBars.Children.Add(new Border { Style = (Style)Resources["Bar"], Height = 3 });
        }
        for (int i = 0; i < 24; i++)
        {
            ScreenHourBars.Children.Add(new Border { Style = (Style)Resources["Bar"], Width = 6, Margin = new Thickness(0, 0, 2.2, 0), Height = 2 });
        }
        // A stat card each: name, the number large, one line of detail, and a small ring.
        string[] names = ["CPU", "MEMORY", "GPU", "DISK"];
        for (int i = 0; i < 4; i++)
        {
            _sysRings[i] = new Ring { Thickness = 4, Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(_sysRings[i], Dock.Right);
            _sysRingTexts[i] = new TextBlock { Style = (Style)Resources["Big"], FontSize = 26, Margin = new Thickness(0, 6, 0, 0) };
            _sysDetails[i] = new TextBlock { Style = (Style)Resources["Small"], TextTrimming = TextTrimming.CharacterEllipsis };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = names[i], Style = (Style)Resources["Label"] });
            text.Children.Add(_sysRingTexts[i]);
            text.Children.Add(_sysDetails[i]);
            var card = new DockPanel();
            card.Children.Add(_sysRings[i]);
            card.Children.Add(text);
            SysRings.Children.Add(new Border { Style = (Style)Resources["Panel"], Child = card });
        }
        InitControls();
        InitCalendar();
        InitNotifications();
        InitHome();
        InitTimers();
        InitNoteTools();
        InitReminderForm();
        InitPages();
        InitSearch();
        ShowPage(DashPage.Home);
    }

    Button DockButton(string glyph, string name)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)Resources["Icons"], FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center };
        var b = new Button { Content = icon, Style = (Style)Resources["DockTab"], ToolTip = name };
        AutomationProperties.SetName(b, name);
        return b;
    }

    /// <summary>What an empty page shows: an icon in a soft circle, a title and one line of help.</summary>
    FrameworkElement EmptyState(string glyph, string title, string hint)
    {
        var circle = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = _hover, HorizontalAlignment = HorizontalAlignment.Center };
        circle.Child = new TextBlock { Text = glyph, FontFamily = (FontFamily)Resources["Icons"], FontSize = 20, Foreground = _text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 340 };
        panel.Children.Add(circle);
        panel.Children.Add(new TextBlock { Text = title, Style = (Style)Resources["Body"], FontWeight = FontWeights.SemiBold, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 4) });
        panel.Children.Add(new TextBlock { Text = hint, Style = (Style)Resources["Small"], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        return panel;
    }

    static void Inner(Button button, Action action) => button.Click += (_, e) =>
    {
        e.Handled = true;
        action();
    };

    IslandTheme? _lastTheme;
    bool _outlines;

    /// <summary>Fine outlines around tiles (setting "Outlines"); off by default.</summary>
    public void SetOutlines(bool on)
    {
        if (_outlines != on)
        {
            _outlines = on;
            if (_lastTheme is { } t)
            {
                ApplyTheme(t);
            }
        }
    }

    public void ApplyTheme(IslandTheme t)
    {
        Color text = IslandView.ParseColor(t.TextColor);
        _text = Frozen(new SolidColorBrush(text));
        _secondary = Frozen(new SolidColorBrush(IslandView.ParseColor(t.SecondaryTextColor)));
        _hover = Tint(text, 0.14);
        _track = Tint(text, 0.16);
        _back = Frozen(new SolidColorBrush(IslandView.ParseColor(t.BackgroundColor) with { A = 255 }));
        Resources["TextBrush"] = _text;
        Resources["SecondaryBrush"] = _secondary;
        // Glass cards: a little lighter at the top, with a fine rim that catches the light.
        // Gloss: Loop's glass panels, lit diagonally from the top-left corner.
        Resources["TileBrush"] = t.GlossLight > 0
            ? Frozen(new LinearGradientBrush(Alpha(text, 0.07 + t.GlossLight * 0.0007), Alpha(text, 0.045), new Point(0, 0), new Point(1, 1)))
            : t.GlassSheen == 0 ? Tint(text, 0.075)
            : Frozen(new LinearGradientBrush(Alpha(text, 0.075 + t.GlassSheen * 0.0005), Alpha(text, 0.06), 90));
        _lastTheme = t;
        // Outlines are off by default (minimal look): tiles stand apart by shade alone.
        Resources["TileStrokeBrush"] = !_outlines ? Brushes.Transparent
            : t.GlassSheen == 0 ? Tint(text, 0.08)
            : Frozen(new LinearGradientBrush(Alpha(text, 0.05 + t.GlassSheen * 0.0012), Alpha(text, 0.02), 90));
        Resources["TileHoverBrush"] = Tint(text, 0.11);
        Resources["HoverBrush"] = _hover;
        Resources["BackBrush"] = _back;
        _accent = Frozen(new SolidColorBrush(IslandView.ParseColor(t.AccentColor) with { A = 255 }));
        Resources["AccentBrush"] = _accent;
        Resources["AccentSoftBrush"] = Tint(IslandView.ParseColor(t.AccentColor) with { A = 255 }, 0.2);
        FontFamily = new FontFamily($"{t.FontFamily}, Segoe UI");
        CloseButton.Style = (Style)FindResource(t.TrafficLights ? "TrafficClose" : "HeaderButton");
        foreach (Border bar in ScreenBars.Children.Cast<Border>().Concat(ScreenHourBars.Children.Cast<Border>()))
        {
            bar.Background = _track;
        }
        SetArtColor(_artColor); // Made readable on this theme's background.
        ShowPage(Page); // Dock colors.
    }

    static SolidColorBrush Tint(Color c, double opacity) => Frozen(new SolidColorBrush(Alpha(c, opacity)));

    static Color Alpha(Color c, double opacity) => Color.FromArgb((byte)Math.Round(255 * opacity), c.R, c.G, c.B);

    static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    // Pages

    public void ShowPage(DashPage page)
    {
        var before = Page;
        bool changed = page != before;
        Page = page;
        foreach (var (p, element) in _pages)
        {
            element.Visibility = Vis(p == page);
        }
        if (changed)
        {
            SlidePage(before, page);
        }
        HeaderSubtitle(page);
        PageTitle.Text = Title(page);
        foreach (var (p, b) in _dock)
        {
            bool current = p == page;
            b.Foreground = current ? _back : _secondary;
        }
        PlaceDockHighlight(glide: changed);
        if (_windowsSettings is not null)
        {
            _windowsSettings.Foreground = _secondary; // Never "current": it opens another app.
        }
        if (changed)
        {
            PageChanged?.Invoke(page);
            if (page == DashPage.Search || before == DashPage.Search)
            {
                EnterSearch(page == DashPage.Search);
            }
        }
    }

    static Visibility Vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Moves between pages with the keyboard: Ctrl and 1 to 9 open the dock's pages in order; the left and right
    /// arrows go one page along, unless a text box, slider or list has the keyboard. True when the key was used.
    /// </summary>
    public bool PageKey(Key key, ModifierKeys modifiers)
    {
        var shown = DockItems.Select(d => d.Page).Where(p => _dock[p].Visibility == Visibility.Visible).ToList();
        DashPage to;
        if (modifiers == ModifierKeys.Control && key is >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9)
        {
            to = PageKeys.Number(shown, Page, key >= Key.NumPad1 ? key - Key.NumPad0 : key - Key.D0);
        }
        else if (modifiers == ModifierKeys.None && key is Key.Left or Key.Right && !TakesArrows(Keyboard.FocusedElement))
        {
            to = PageKeys.Move(shown, Page, key == Key.Right ? 1 : -1);
        }
        else
        {
            return false;
        }
        if (to != Page)
        {
            _dock[to].Focus(); // Tab then goes on from the page's own place in the dock. Search gives the keyboard to its box.
            ShowPage(to);
        }
        return true;
    }

    static bool TakesArrows(IInputElement? focused) =>
        focused is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or Slider or ComboBox or ListBox or System.Windows.Controls.Primitives.ScrollBar;

    public void SetControlsAvailable(bool on)
    {
        SetDockAvailable(DashPage.Controls, on);
        if (!on && Page == DashPage.Controls)
        {
            ShowPage(DashPage.Home);
        }
    }

    public void SetMusicAvailable(bool on)
    {
        _musicAvailable = on;
        MusicPagePlayer.Visibility = Vis(on);
        MusicPageEmpty.Visibility = Vis(!on);
        if (Page == DashPage.Music)
        {
            HeaderSubtitle(Page);
        }
    }

    // Header

    public void SetDate(DateTime now)
    {
        _today = now.ToString("dddd, d MMMM", System.Globalization.CultureInfo.CurrentCulture);
        HeaderSubtitle(Page);
        SetClockTile(now);
    }

    public void SetBattery(BatteryState b, Brush fill)
    {
        HeaderBattery.Visibility = Vis(b.HasBattery);
        if (b.HasBattery)
        {
            // "95% · Charging" on a soft pill tinted like the battery (green while charging).
            string percent = b.Percent >= 0 ? $"{b.Percent}%" : "";
            HeaderBatteryText.Text = b.Charging ? (percent.Length > 0 ? $"{percent} · Charging" : "Charging") : percent;
            HeaderBatteryText.Foreground = b.Charging || b.AcOnline ? fill : _text;
            HeaderBattery.Background = (b.Charging || b.AcOnline) && fill is SolidColorBrush tint ? Tint(tint.Color, 0.16) : _hover;
            HeaderBatteryGlyph.Set(b.Percent >= 0 ? b.Percent / 100.0 : 1, b.Charging, fill, _track, _text, _back);
        }
    }

    // Screen time

    public void SetScreenTime(ScreenTimeDay day, DateTime now, bool enabled, Func<string, ImageSource?> icon)
    {
        double total = day.Date == DateOnly.FromDateTime(now) ? day.TotalSeconds : 0;
        string totalText = enabled || total > 0 ? ScreenTimeDay.Format(total) : "Off";
        ScreenTotal.Text = ScreenPageTotal.Text = _todayTotal = totalText;
        var top = total > 0 ? day.Top(5).ToList() : [];
        if (top.Count > 0)
        {
            TopAppIcon.Source = icon(top[0].Path);
            TopAppText.Text = $"{top[0].Name} · {ScreenTimeDay.Format(top[0].Seconds)}";
        }
        else
        {
            TopAppIcon.Source = null;
            TopAppText.Text = enabled ? "Nothing yet today" : "Turn it on in Settings";
        }

        // The last 8 hours on the tile, the whole day on the page; the current hour is bright.
        double[] hours = day.Date == DateOnly.FromDateTime(now) && day.Hours is { Length: 24 } h ? h : new double[24];
        for (int i = 0; i < 8; i++)
        {
            int hour = now.Hour - 7 + i;
            Bar((Border)ScreenBars.Children[i], hour >= 0 ? hours[hour] : 0, 16, hour == now.Hour);
        }
        for (int i = 0; i < 24; i++)
        {
            Bar((Border)ScreenHourBars.Children[i], hours[i], 150, i == now.Hour);
        }

        ScreenAppList.Children.Clear();
        double max = top.Count > 0 ? top[0].Seconds : 1;
        foreach (var app in top)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var image = new Image { Source = icon(app.Path), Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0) };
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = app.Name, Style = (Style)Resources["Body"] });
            var track = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = _track, Margin = new Thickness(0, 3, 12, 0) };
            var fill = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = _text, HorizontalAlignment = HorizontalAlignment.Left };
            track.Child = fill;
            track.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * Math.Clamp(app.Seconds / max, 0, 1);
            name.Children.Add(track);
            var time = new TextBlock { Text = ScreenTimeDay.Format(app.Seconds), Style = (Style)Resources["Small"], VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(time, 2);
            row.Children.Add(image);
            row.Children.Add(name);
            row.Children.Add(time);
            ScreenAppList.Children.Add(row);
        }
        if (top.Count == 0)
        {
            ScreenAppList.Children.Add(new TextBlock
            {
                Style = (Style)Resources["Small"],
                TextWrapping = TextWrapping.Wrap,
                Text = enabled ? "Apps you use today appear here. Counted on this PC only." : "Screen time is off (Settings > Features).",
            });
        }
    }

    void Bar(Border bar, double seconds, double max, bool now)
    {
        bar.Height = 3 + Math.Clamp(seconds / 3600, 0, 1) * (max - 3);
        bar.Background = now ? _text : _track;
    }

    // System

    public void SetStats(SystemSample s)
    {
        double?[] home = [s.Cpu, s.Memory, s.Disk];
        Ring[] rings = [CpuRing, RamRing, DiskRing];
        TextBlock[] texts = [CpuRingText, RamRingText, DiskRingText];
        for (int i = 0; i < 3; i++)
        {
            rings[i].Set((home[i] ?? 0) / 100, _text, _track);
            texts[i].Text = SystemStats.FormatPercent(home[i]);
        }
        double?[] all = [s.Cpu, s.Memory, s.Gpu, s.Disk];
        for (int i = 0; i < 4; i++)
        {
            _sysRings[i].Set((all[i] ?? 0) / 100, _text, _track);
            _sysRingTexts[i].Text = SystemStats.FormatPercent(all[i]);
        }
        _sysDetails[0].Text = Environment.ProcessorCount + " threads";
        _sysDetails[1].Text = s.MemoryTotalGb > 0 ? $"{s.MemoryUsedGb:0.0} of {s.MemoryTotalGb:0.0} GB" : "In use";
        _sysDetails[2].Text = s.Gpu is null ? "Not available" : "Graphics load";
        _sysDetails[3].Text = "Active time";
        SysDownText.Text = $"↓ {SystemStats.FormatRate(s.DownBytesPerSecond)}";
        SysUpText.Text = $"↑ {SystemStats.FormatRate(s.UpBytesPerSecond)}";
        AddSpark(s);
    }

    // Weather, or what's playing

    public void SetWeather(bool enabled, WeatherNow? w, string? error, DateTimeOffset now)
    {
        WeatherContent.Visibility = Vis(enabled);
        NowPlayingContent.Visibility = Vis(!enabled);
        AutomationProperties.SetName(ThirdTile, enabled ? "Weather" : "Now playing");
        if (!enabled)
        {
            return;
        }
        if (w is null)
        {
            WeatherTemp.Text = "–";
            WeatherGlyph.Text = "";
            WeatherDesc.Text = error ?? "Loading…";
            WeatherUpdated.Text = "";
            return;
        }
        WeatherTemp.Text = $"{Math.Round(w.Temperature)}°";
        WeatherGlyph.Text = WeatherIcon(w);
        WeatherDesc.Text = $"{w.Description} · {w.Place}";
        WeatherUpdated.Text = error is null ? $"Updated {Ago(now - w.Updated)}" : "Couldn't update";
    }

    public static string WeatherIcon(WeatherNow w) => w.Kind switch
    {
            WeatherKind.Clear => w.IsDay ? "" : "",
            WeatherKind.Storm => "",
            _ => "",
    };

    (string Title, string Artist)? _song;
    ImageSource? _songArt;

    public void SetNowPlaying(MediaInfo? m, ImageSource? art)
    {
        bool move = _song is not null && m is not null && IsVisible && !_reducedMotion;
        bool newSong = move && (m!.Title, m.Artist) != _song;
        _song = m is null ? null : (m.Title, m.Artist);
        ShowArt(art, fade: move && !ReferenceEquals(art, _songArt));
        _songArt = art;
        NowTitle.Text = m is null ? "Nothing playing" : m.Title.Length > 0 ? m.Title : "Unknown title";
        NowArtist.Text = m is null ? "Play music in any app" : string.Join(" · ", new[] { m.Artist, m.AppName }.Where(x => x.Length > 0));
        NowPlayButton.Visibility = Vis(m is not null);
        NowPlayButton.IsEnabled = m?.CanPlayPause ?? false;
        NowPlayButton.Content = m?.IsPlaying == true ? "" : "";
        SetMusicTile(m);
        SetMusicPage(m, art);
        if (newSong)
        {
            Motion.NewSong(NowTitle, NowArtist, MusicTileTitle, MusicTileArtist, MusicPageTitle, MusicPageArtist);
        }
    }

    /// <summary>The song's picture on the Home tiles and the Music page; from one song to the next it cross-fades.</summary>
    void ShowArt(ImageSource? art, bool fade)
    {
        Brush picture = art is null ? _hover : Frozen(new ImageBrush(art) { Stretch = Stretch.UniformToFill });
        foreach (var frame in new[] { NowArt, MusicTileArt, MusicPageArt })
        {
            Motion.ShowPicture(frame, picture, fade);
        }
    }

    // Focus

    public void SetFocus(FocusTimer f, DateTimeOffset now)
    {
        string time = FocusTimer.Format(f.Shown(now));
        FocusTime.Text = FocusBigTime.Text = time;
        string label = f.Mode switch
        {
            FocusMode.Pomodoro => f.OnBreak ? "BREAK" : "FOCUS",
            FocusMode.Timer => "TIMER",
            _ => "STOPWATCH",
        };
        FocusLabel.Text = label;
        string status = f.IsRunning
            ? f.Mode switch { FocusMode.Pomodoro => f.OnBreak ? "On a break" : "Focusing", FocusMode.Timer => "Counting down", _ => "Running" }
            : f.HasStarted ? "Paused" : "Ready";
        FocusStatus.Text = status;
        FocusPageStatus.Text = f.Mode == FocusMode.Pomodoro ? $"{(f.OnBreak ? "Break" : "Focus")} · {status}" : status;
        FocusPlayButton.Content = FocusPagePlay.Content = f.IsRunning ? "" : "";
        FocusSkipButton.Visibility = Vis(f.Mode == FocusMode.Pomodoro);
        SetFocusExtras(f, _timerMinutes);
        foreach (Button b in FocusModes.Children)
        {
            bool active = (string)b.Tag == f.Mode.ToString();
            b.Background = active ? _text : _hover;
            b.Foreground = active ? _back : _text;
        }
    }

    // Clipboard

    /// <summary>The page lists every item, pinned first; the Home tile shows the two copied last.</summary>
    public void SetClipboard(IReadOnlyList<ClipboardItem> items, bool canPin, bool enabled, DateTimeOffset now)
    {
        ClipTileOff.Visibility = ClipPageOff.Visibility = Vis(!enabled);
        ClipTileList.Visibility = Vis(enabled);
        ClipClearButton.Visibility = Vis(enabled && items.Any(i => !i.Pinned));

        ClipTileList.Children.Clear();
        foreach (var item in items.OrderByDescending(i => i.Copied).Take(2))
        {
            ClipTileList.Children.Add(ClipRow(item, now, compact: true, canPin));
        }
        if (enabled && items.Count == 0)
        {
            ClipTileList.Children.Add(new TextBlock { Style = (Style)Resources["Small"], Text = "Copy text, a picture or files to see them here." });
        }

        ClipPageList.Children.Clear();
        if (enabled)
        {
            foreach (var item in items)
            {
                ClipPageList.Children.Add(ClipRow(item, now, compact: false, canPin));
            }
            if (items.Count == 0)
            {
                var empty = EmptyState("\uE77F", "Nothing copied yet", "Copy text, a picture or files in any app and it shows up here. Click it later to copy it again; pin it to keep it.");
                empty.Margin = new Thickness(0, 70, 0, 0);
                ClipPageList.Children.Add(empty);
            }
        }
    }

    FrameworkElement ClipRow(ClipboardItem item, DateTimeOffset now, bool compact, bool canPin)
    {
        var row = new DockPanel { Margin = new Thickness(0, compact ? 2 : 1, 0, compact ? 2 : 1), LastChildFill = true, Background = Brushes.Transparent };
        var copy = new Button { Content = "\uE8C8", Style = (Style)Resources["IconButton"], Width = 24, Height = 24, FontSize = 11, ToolTip = "Copy again" };
        AutomationProperties.SetName(copy, "Copy again");
        Inner(copy, () => ClipboardCopy?.Invoke(item));
        DockPanel.SetDock(copy, Dock.Right);
        row.Children.Add(copy);
        if (!compact)
        {
            var delete = new Button { Content = "\uE711", Style = (Style)Resources["IconButton"], Width = 24, Height = 24, FontSize = 10, ToolTip = "Remove" };
            AutomationProperties.SetName(delete, "Remove from history");
            Inner(delete, () => ClipboardDelete?.Invoke(item));
            DockPanel.SetDock(delete, Dock.Right);
            row.Children.Add(delete);

            string pinText = item.Pinned ? "Unpin" : canPin ? "Pin: keep it at the top" : $"Up to {ClipboardHistory.MaxPinned} items can be pinned: unpin one first";
            var pin = new Button
            {
                Content = item.Pinned ? "\uE77A" : "\uE718",
                Style = (Style)Resources["IconButton"], Width = 24, Height = 24, FontSize = 11,
                ToolTip = pinText,
                IsEnabled = item.Pinned || canPin,
            };
            ToolTipService.SetShowOnDisabled(pin, true);
            AutomationProperties.SetName(pin, item.Pinned ? "Unpin" : "Pin");
            Inner(pin, () => ClipboardPin?.Invoke(item));
            DockPanel.SetDock(pin, Dock.Right);
            row.Children.Add(pin);
        }
        var age = new TextBlock { Text = ClipboardHistory.Ago(now - item.Copied), Style = (Style)Resources["Small"], Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(age, Dock.Right);
        row.Children.Add(age);
        var lead = ClipLead(item, compact);
        DockPanel.SetDock(lead, Dock.Left);
        row.Children.Add(lead);
        var label = new TextBlock { Text = item.Label, Style = (Style)Resources["Body"], FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (item.Kind == ClipKind.Files)
        {
            label.ToolTip = string.Join("\n", item.Files.Take(10)) + (item.Files.Count > 10 ? $"\n+ {item.Files.Count - 10} more" : "");
        }
        row.Children.Add(label);
        if (!compact)
        {
            row.Cursor = Cursors.Hand;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ClipboardCopy?.Invoke(item);
            };
        }
        return row;
    }

    /// <summary>What sits before the label: a small picture, or an icon for text and files, with a pin mark on pinned items.</summary>
    FrameworkElement ClipLead(ClipboardItem item, bool compact)
    {
        FrameworkElement lead;
        if (item.Kind == ClipKind.Picture && ClipPictures.Thumbnail(item.Picture!) is { } thumbnail)
        {
            double height = compact ? 18 : 32;
            lead = new Border
            {
                CornerRadius = new CornerRadius(4),
                Width = Math.Min(height * 2, Math.Max(height, height * thumbnail.PixelWidth / Math.Max(1, thumbnail.PixelHeight))),
                Height = height,
                Margin = new Thickness(0, 1, 7, 1),
                Background = new ImageBrush(thumbnail) { Stretch = Stretch.UniformToFill },
            };
        }
        else
        {
            string glyph = item.Kind switch
            {
                ClipKind.Files => item.Files.Count == 1 ? "\uE7C3" : "\uE8B7",
                ClipKind.Picture => "\uE91B",
                _ => "\uE8A5",
            };
            lead = new TextBlock { Text = glyph, FontFamily = (FontFamily)Resources["Icons"], FontSize = 11, Foreground = _secondary, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        }
        if (!item.Pinned)
        {
            return lead;
        }
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = "\uE840", FontFamily = (FontFamily)Resources["Icons"], FontSize = 10, Foreground = _text, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Pinned" });
        panel.Children.Add(lead);
        return panel;
    }

    // Notes

    /// <summary>Newest first. <paramref name="editing"/> is loaded into the editor (null: the newest).</summary>
    public void SetNotes(IReadOnlyList<Note> notes, Note? editing, DateTimeOffset now, bool focusEditor = false)
    {
        var latest = notes.Count > 0 ? notes[0] : null;
        if (latest is null)
        {
            NoteTitle.Text = "No notes yet";
            NoteProgress.Text = "Click + to write one";
            NoteEditedText.Text = "";
        }
        else
        {
            var s = NoteSummary.Of(latest.Text);
            NoteTitle.Text = s.Title;
            NoteProgress.Text = s.Total > 0 ? $"{s.Done}/{s.Total} done" : "";
            NoteEditedText.Text = $"Edited {Ago(now - latest.Updated)}";
        }

        editing ??= notes.Contains(_editing!) ? _editing : latest;
        NoteList.Children.Clear();
        foreach (var note in notes)
        {
            var s = NoteSummary.Of(note.Text);
            var item = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 1, 0, 1),
                Background = note == editing ? _hover : Brushes.Transparent,
                Cursor = Cursors.Hand,
            };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = s.Title, Style = (Style)Resources["Body"], FontSize = 12 });
            text.Children.Add(new TextBlock { Text = s.Total > 0 ? $"{s.Done}/{s.Total} done · {Ago(now - note.Updated)}" : Ago(now - note.Updated), Style = (Style)Resources["Small"], FontSize = 10.5 });
            item.Child = text;
            item.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                CloseReminderForm();
                SetNotes(notes, note, DateTimeOffset.Now);
            };
            NoteList.Children.Add(item);
        }

        if (!ReferenceEquals(editing, _editing))
        {
            HideNoteReminder(); // It belonged to the note that was open.
            _editing = editing;
            _loadingNote = true;
            NoteEditor.Text = editing?.Text ?? "";
            _loadingNote = false;
        }
        else if (editing is not null && NoteEditor.Text != editing.Text)
        {
            // The open note changed from outside the editor (a line added by the New reminder form):
            // show it, or the next keystroke would save the old text over it.
            int caret = NoteEditor.CaretIndex;
            _loadingNote = true;
            NoteEditor.Text = editing.Text;
            _loadingNote = false;
            NoteEditor.CaretIndex = Math.Min(caret, NoteEditor.Text.Length);
        }
        NoteEditor.IsEnabled = NoteDeleteButton.IsEnabled = editing is not null;
        UpdateNoteFooter();
        UpdateNoteTasks();
        if (focusEditor && editing is not null)
        {
            CloseReminderForm(); // A new note (or the quick-note shortcut) wants the editor.
            FocusNow(NoteEditor);
            NoteEditor.CaretIndex = NoteEditor.Text.Length;
        }
    }

    /// <summary>
    /// The keyboard goes to the box at once, not after the next layout: what is typed right after a shortcut belongs in it.
    /// The first time the dashboard opens, its pages come into being only with that layout.
    /// </summary>
    static void FocusNow(TextBox box)
    {
        if (!box.Focus())
        {
            box.UpdateLayout();
            box.Focus();
        }
    }

    /// <summary>"just now", "4 min ago", "2 h ago", "3 days ago".</summary>
    static string Ago(TimeSpan age) =>
        age.TotalMinutes < 1 ? "just now"
        : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min ago"
        : age.TotalDays < 1 ? $"{(int)age.TotalHours} h ago"
        : age.TotalDays < 2 ? "yesterday"
        : $"{(int)age.TotalDays} days ago";
}
