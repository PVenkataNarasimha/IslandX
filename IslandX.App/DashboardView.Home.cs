using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Home you can arrange (Edit: remove a widget, add one from a searchable list, undo), the dock's
/// hideable pages, the header's subtitle, and the Clock, Now playing, Water and Message widgets
/// plus the Message page. Choices are reported as events; the island window saves them.
/// </summary>
public partial class DashboardView
{
    static readonly Brush Red = Frozen(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)));

    readonly Dictionary<string, Button> _homeTiles = [];
    readonly Dictionary<DashPage, bool> _dockAvailable = [];
    List<string> _widgets = [.. HomeWidgets.Default];
    HashSet<string> _dockHidden = [];
    bool _editMode;
    (string Id, int Index)? _removed;
    readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    string _today = "";

    /// <summary>The Home widgets changed (ids, in order).</summary>
    public event Action<List<string>>? HomeWidgetsChanged;

    /// <summary>The pages taken off the dock changed (DashPage names).</summary>
    public event Action<List<string>>? DockHiddenChanged;

    public event Action? WaterAdd, MessageFlash;
    public event Action? MediaPrevious, MediaNext;

    /// <summary>An edit to "Your message" from the Message page.</summary>
    public event Action<Action<IslandSettings>>? MessageEdit;

    void InitHome()
    {
        _homeTiles["screen"] = ScreenTile;
        _homeTiles["system"] = SystemTile;
        _homeTiles["weather"] = ThirdTile;
        _homeTiles["music"] = MusicTile;
        _homeTiles["focus"] = FocusTile;
        _homeTiles["clipboard"] = ClipTile;
        _homeTiles["notes"] = NotesTile;
        _homeTiles["clock"] = ClockTile;
        _homeTiles["water"] = WaterTile;
        _homeTiles["message"] = MessageTile;

        MusicTile.Click += (_, _) => ShowPage(DashPage.Music);
        MessageTile.Click += (_, _) => ShowPage(DashPage.Message);
        WaterTile.Click += (_, _) => ShowPage(DashPage.Focus);
        Inner(MusicTilePlay, () => MediaPlayPause?.Invoke());
        Inner(MusicTilePrev, () => MediaPrevious?.Invoke());
        Inner(MusicTileNext, () => MediaNext?.Invoke());
        Inner(WaterAddButton, () => WaterAdd?.Invoke());
        Inner(MessageTileFlash, () => MessageFlash?.Invoke());

        EditButton.Click += (_, _) => SetEditing(true);
        AddWidgetButton.Click += (_, _) => OpenAddPanel();
        DoneButton.Click += (_, _) => SetEditing(false);
        AddWidgetClose.Click += (_, _) => AddWidgetPanel.Visibility = Visibility.Collapsed;
        AddWidgetSearch.TextChanged += (_, _) => RenderAddList();
        UndoButton.Click += (_, _) => Undo();
        _undoTimer.Tick += (_, _) =>
        {
            _undoTimer.Stop();
            UndoBar.Visibility = Visibility.Collapsed;
            _removed = null;
        };
        InitMessagePage();
        LayoutHome();
    }

    // Home layout and editing

    /// <summary>From settings: the widgets on Home (null = default) and the pages hidden from the dock.</summary>
    public void SetHomeLayout(IReadOnlyList<string>? widgets, IEnumerable<string> dockHidden)
    {
        _widgets = [.. widgets ?? HomeWidgets.Default];
        _dockHidden = [.. dockHidden];
        LayoutHome();
        RenderDock();
    }

    void LayoutHome()
    {
        AddWidgetButton.IsEnabled = _widgets.Count < HomeWidgets.Slots;
        AddWidgetButton.ToolTip = _widgets.Count < HomeWidgets.Slots ? null : "Home is full: remove a widget first";
        foreach (var (id, tile) in _homeTiles)
        {
            int i = _widgets.IndexOf(id);
            tile.Visibility = Vis(i >= 0);
            if (i >= 0)
            {
                Grid.SetRow(tile, i / 3);
                Grid.SetColumn(tile, i % 3);
            }
        }
        RenderEditLayer();
    }

    void SetEditing(bool on)
    {
        _editMode = on;
        if (on && Page != DashPage.Home)
        {
            ShowPage(DashPage.Home);
        }
        EditButton.Visibility = Vis(!on && Page == DashPage.Home);
        DoneButton.Visibility = Vis(on);
        AddWidgetButton.Visibility = Vis(on);
        AddWidgetPanel.Visibility = Visibility.Collapsed;
        RenderEditLayer();
        RenderDock();
    }

    /// <summary>The dashboard closed: leave edit mode.</summary>
    public void EndEditing()
    {
        if (_editMode)
        {
            SetEditing(false);
        }
    }

    void RenderEditLayer()
    {
        HomeEditLayer.Children.Clear();
        HomeEditLayer.Visibility = Vis(_editMode);
        if (!_editMode)
        {
            return;
        }
        for (int slot = 0; slot < HomeWidgets.Slots; slot++)
        {
            FrameworkElement e;
            if (slot < _widgets.Count)
            {
                string id = _widgets[slot];
                var badge = new Button
                {
                    Content = "",
                    Style = (Style)Resources["IconButton"],
                    Width = 20,
                    Height = 20,
                    FontSize = 9,
                    Background = Red,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(2, 0, 0, 0),
                };
                AutomationProperties.SetName(badge, "Remove " + HomeWidgets.Find(id)?.Name);
                badge.Click += (_, _) => Remove(id);
                e = badge;
            }
            else
            {
                var add = new Button
                {
                    Content = "",
                    Style = (Style)Resources["IconButton"],
                    Width = 40,
                    Height = 40,
                    FontSize = 15,
                    Background = _hover,
                };
                AutomationProperties.SetName(add, "Add widget");
                add.Click += (_, _) => OpenAddPanel();
                e = add;
            }
            Grid.SetRow(e, slot / 3);
            Grid.SetColumn(e, slot % 3);
            HomeEditLayer.Children.Add(e);
        }
    }

    void Remove(string id)
    {
        int index = _widgets.IndexOf(id);
        if (index < 0)
        {
            return;
        }
        _widgets.RemoveAt(index);
        _removed = (id, index);
        UndoText.Text = $"Removed {HomeWidgets.Find(id)?.Name}";
        UndoBar.Visibility = Visibility.Visible;
        _undoTimer.Stop();
        _undoTimer.Start();
        PublishWidgets();
    }

    void Undo()
    {
        if (_removed is { } r && !_widgets.Contains(r.Id) && _widgets.Count < HomeWidgets.Slots)
        {
            _widgets.Insert(Math.Min(r.Index, _widgets.Count), r.Id);
            PublishWidgets();
        }
        _removed = null;
        _undoTimer.Stop();
        UndoBar.Visibility = Visibility.Collapsed;
    }

    void PublishWidgets()
    {
        LayoutHome();
        HomeWidgetsChanged?.Invoke([.. _widgets]);
    }

    void OpenAddPanel()
    {
        UndoBar.Visibility = Visibility.Collapsed;
        AddWidgetSearch.Text = "";
        AddWidgetPanel.Visibility = Visibility.Visible;
        RenderAddList();
        AddWidgetSearch.Focus();
    }

    void RenderAddList()
    {
        AddWidgetList.Children.Clear();
        foreach (var w in HomeWidgets.Available(_widgets, AddWidgetSearch.Text))
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = w.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Foreground = _text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = w.Name, Style = (Style)Resources["Body"], FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = w.Description, Style = (Style)Resources["Small"] });
            content.Children.Add(text);
            var b = new Button { Style = (Style)Resources["Tile"], Content = content, Width = 170, Height = 54, Margin = new Thickness(0, 0, 6, 6) };
            AutomationProperties.SetName(b, "Add " + w.Name);
            b.Click += (_, _) =>
            {
                if (_widgets.Count < HomeWidgets.Slots)
                {
                    _widgets.Add(w.Id);
                    PublishWidgets();
                }
                AddWidgetPanel.Visibility = Visibility.Collapsed;
            };
            AddWidgetList.Children.Add(b);
        }
        if (AddWidgetList.Children.Count == 0)
        {
            AddWidgetList.Children.Add(new TextBlock { Text = "Every widget is already on Home.", Style = (Style)Resources["Small"] });
        }
    }

    // Dock: pages can be taken off (edit mode) and put back with +

    void SetDockAvailable(DashPage page, bool on)
    {
        _dockAvailable[page] = on;
        RenderDock();
    }

    void RenderDock()
    {
        foreach (var (page, button) in _dock)
        {
            bool available = !_dockAvailable.TryGetValue(page, out bool a) || a;
            bool hidden = page != DashPage.Home && _dockHidden.Contains(page.ToString());
            button.Visibility = Vis(available && (!hidden || _editMode));
            button.Opacity = hidden ? 0.35 : 1;
            button.ToolTip = _editMode && page != DashPage.Home
                ? (hidden ? "Put back on the dock" : "Take off the dock")
                : DockItems.First(d => d.Page == page).Name;
        }
    }

    /// <summary>In edit mode a dock click shows or hides that page instead of opening it.</summary>
    bool DockEditClick(DashPage page)
    {
        if (!_editMode || page == DashPage.Home)
        {
            return false;
        }
        if (!_dockHidden.Remove(page.ToString()))
        {
            _dockHidden.Add(page.ToString());
        }
        RenderDock();
        DockHiddenChanged?.Invoke([.. _dockHidden]);
        return true;
    }

    // Header

    void HeaderSubtitle(DashPage page)
    {
        DateText.Text = page switch
        {
            DashPage.Home => _today,
            DashPage.Music => "Now playing",
            DashPage.Controls => "Sound, light and radios",
            DashPage.Calendar => "Your day",
            DashPage.Notifications => "Recent alerts",
            DashPage.Focus => "Focus and intervals",
            DashPage.ScreenTime => "Where your time goes",
            DashPage.Clipboard => "Recent copies",
            DashPage.Notes => "Right at the top",
            DashPage.System => "Power, network and load",
            DashPage.Message => "Notch banner",
            DashPage.Weather => "Today and the next days",
            DashPage.Units => "Convert anything, offline",
            _ => "",
        };
        EditButton.Visibility = Vis(page == DashPage.Home && !_editMode);
        if (page != DashPage.Home && _editMode)
        {
            SetEditing(false);
        }
    }

    // Widgets

    void SetClockTile(DateTime now)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        ClockTileTime.Text = Clock.Time(now, ClockFormat.Windows, culture);
        ClockTileDate.Text = now.ToString("dddd, d MMM", culture);
    }

    void SetMusicTile(MediaInfo? m, ImageSource? art)
    {
        MusicTileTitle.Text = m is null ? "Nothing playing" : m.Title.Length > 0 ? m.Title : "Unknown title";
        MusicTileArtist.Text = m is null ? "Play music in any app" : m.Artist;
        MusicTilePlay.Content = m?.IsPlaying == true ? "" : "";
        MusicTilePlay.IsEnabled = m?.CanPlayPause ?? false;
        MusicTilePrev.IsEnabled = m?.CanPrevious ?? false;
        MusicTileNext.IsEnabled = m?.CanNext ?? false;
        MusicTileArt.Background = art is null ? _hover : Frozen(new ImageBrush(art) { Stretch = Stretch.UniformToFill });
    }

    public void SetWater(int glasses, int goal)
    {
        WaterTileCount.Text = $"{glasses} / {goal}";
        SetWaterPage(glasses, goal);
    }

    // Message page

    static readonly string[] MessageSwatches = ["#FFFFFF", "#FFF1C1", "#FFB347", "#FF7A59", "#FF4D6D", "#B983FF", "#7FE0C8", "#5AC8FA"];
    bool _loadingMessage;
    IslandSettings? _message;

    void InitMessagePage()
    {
        MessageInput.TextChanged += (_, _) =>
        {
            MessageCount.Text = $"{MessageInput.Text.Length}/{IslandText.MessageMaxLength}";
            if (!_loadingMessage)
            {
                string text = MessageInput.Text;
                MessageEdit?.Invoke(s => s.MessageText = text);
            }
        };
        MessageFlashButton.Click += (_, _) => MessageFlash?.Invoke();
        MessageUntil.Click += (_, _) =>
        {
            bool on = MessageUntil.IsChecked == true;
            MessageEdit?.Invoke(s => s.MessageUntilTaken = on);
        };
        foreach (string hex in MessageSwatches)
        {
            var dot = new Button { Style = (Style)Resources["IconButton"], Width = 18, Height = 18, Margin = new Thickness(0, 0, 3, 3), Tag = hex };
            AutomationProperties.SetName(dot, "Colour " + hex);
            dot.Click += (_, _) => MessageEdit?.Invoke(s => s.MessageColor = hex);
            MessageColors.Children.Add(dot);
        }
        Chips(MessageAnimations, [("Slide", MessageAnimation.Slide), ("Fade", MessageAnimation.Fade), ("Type-on", MessageAnimation.TypeOn), ("Scroll", MessageAnimation.Scroll), ("Pulse", MessageAnimation.Pulse)],
            v => MessageEdit?.Invoke(s => s.MessageAnimation = v));
        Chips(MessageFinishes, [("Gradient", MessageFinish.Gradient), ("Solid", MessageFinish.Solid)], v => MessageEdit?.Invoke(s => s.MessageFinish = v));
        Chips(MessageDurations, [("3s", 3), ("5s", 5), ("10s", 10)], v => MessageEdit?.Invoke(s => s.MessageSeconds = v));
    }

    void Chips<T>(Panel panel, (string Label, T Value)[] items, Action<T> chosen)
    {
        foreach (var (label, value) in items)
        {
            var chip = new Button { Style = (Style)Resources["PillButton"], Content = label, Margin = new Thickness(0, 0, 4, 4), Tag = value };
            chip.Click += (_, _) => chosen(value);
            panel.Children.Add(chip);
        }
    }

    /// <summary>Shows "Your message" settings on the Message page and widget.</summary>
    public void SetMessage(IslandSettings s)
    {
        _message = s;
        _loadingMessage = true;
        if (MessageInput.Text != s.MessageText && !MessageInput.IsKeyboardFocused)
        {
            MessageInput.Text = s.MessageText;
        }
        _loadingMessage = false;
        MessageCount.Text = $"{MessageInput.Text.Length}/{IslandText.MessageMaxLength}";
        MessageUntil.IsChecked = s.MessageUntilTaken;
        Brush ink = s.MessageFinish == MessageFinish.Gradient
            ? Frozen(new LinearGradientBrush(IslandView.ParseColor(s.MessageColor), IslandView.ParseColor(IslandText.PartnerColor(s.MessageColor)), 0))
            : Frozen(new SolidColorBrush(IslandView.ParseColor(s.MessageColor)));
        MessagePreview.Text = s.MessageText.Length > 0 ? s.MessageText : "Write a line, then Flash";
        MessagePreview.Foreground = s.MessageText.Length > 0 ? ink : _secondary;
        MessageTileText.Text = s.MessageText.Length > 0 ? s.MessageText : "Write a line of your own";
        MessageTileText.Foreground = s.MessageText.Length > 0 ? ink : _secondary;
        foreach (Button dot in MessageColors.Children)
        {
            string hex = (string)dot.Tag;
            dot.Background = Frozen(new SolidColorBrush(IslandView.ParseColor(hex)));
            dot.Foreground = Brushes.Black;
            dot.FontSize = 10;
            dot.Content = string.Equals(hex, s.MessageColor, StringComparison.OrdinalIgnoreCase) ? "" : ""; // A tick on the chosen one.
        }
        Mark(MessageAnimations, s.MessageAnimation);
        Mark(MessageFinishes, s.MessageFinish);
        Mark(MessageDurations, s.MessageSeconds);
    }

    void Mark<T>(Panel panel, T current)
    {
        foreach (Button chip in panel.Children)
        {
            bool on = Equals(chip.Tag, current);
            chip.Background = on ? _text : _hover;
            chip.Foreground = on ? _back : _text;
        }
    }
}
