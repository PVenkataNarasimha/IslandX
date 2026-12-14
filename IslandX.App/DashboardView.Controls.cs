using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>What a quick tile shows. Busy = an operation is running; the result decides the next state.</summary>
public enum TileState { Off, On, Unavailable, Busy }

/// <summary>The panel that replaces the tiles when a tile's details are open.</summary>
public enum QuickDetail { None, WiFi, Bluetooth, Display, Power }

/// <summary>Everything the Wi-Fi details panel shows. Networks null = scanning.</summary>
public sealed record WiFiDetailView(bool? RadioOn, IReadOnlyList<WiFiNetwork>? Networks, string? Note, string? BusySsid);

/// <summary>Everything the Display details panel shows. Rates null = still reading.</summary>
public sealed record DisplayDetailView(
    Projection Current, IReadOnlyCollection<Projection> Possible, IReadOnlyList<RefreshRates>? Rates, string? Note, string? Busy);

/// <summary>Everything the Power mode details panel shows. Reading null = still reading; Busy = the mode being set.</summary>
public sealed record PowerDetailView(PowerModeReading? Reading, string? Note, PowerMode? Busy);

/// <summary>
/// The Controls page: sound, microphone and brightness on the left; on the right,
/// quick tiles that act directly (Wi-Fi, Bluetooth, IslandX Focus, battery, display, power mode)
/// with detail panels, and shortcuts to Windows pages for what Windows gives apps no
/// switch for (those carry an arrow so they don't look like switches).
/// </summary>
public partial class DashboardView
{
    bool _settingControls; // Set while code moves a slider, so it isn't reported as the user's change.
    readonly Dictionary<string, QuickTile> _tiles = [];
    string? _passwordSsid;

    /// <summary>The user moved the volume slider (0..1).</summary>
    public event Action<float>? VolumeChanged;
    public event Action? MuteToggled;

    /// <summary>The user moved the microphone slider (0..1).</summary>
    public event Action<float>? MicChanged;
    public event Action? MicMuteToggled;

    /// <summary>The user moved a brightness slider: display index, percent.</summary>
    public event Action<int, int>? BrightnessChanged;

    /// <summary>A quick tile's main area was clicked: "wifi", "bluetooth", "focus", "battery".</summary>
    public event Action<string>? QuickTileClicked;

    /// <summary>A details panel opened, or closed (None).</summary>
    public event Action<QuickDetail>? QuickDetailChanged;

    /// <summary>Connect to a network from the list; the password is null for open or saved networks.</summary>
    public event Action<string, string?>? WiFiConnectRequested;
    public event Action? WiFiDisconnectRequested;
    public event Action? QuickDetailRefresh;
    public event Action<Projection>? ProjectionChosen;

    /// <summary>Display device, refresh rate in Hz.</summary>
    public event Action<string, int>? RefreshRateChosen;

    public event Action<PowerMode>? PowerModeChosen;

    /// <summary>An ms-settings: page or a program to open.</summary>
    public event Action<string>? SettingsLinkClicked;

    public QuickDetail Detail { get; private set; }

    void InitControls()
    {
        VolumeSlider.ValueChanged += (_, e) =>
        {
            VolumeText.Text = $"{Math.Round(e.NewValue)}%";
            if (!_settingControls)
            {
                VolumeChanged?.Invoke((float)(e.NewValue / 100));
            }
        };
        MicSlider.ValueChanged += (_, e) =>
        {
            MicText.Text = $"{Math.Round(e.NewValue)}%";
            if (!_settingControls)
            {
                MicChanged?.Invoke((float)(e.NewValue / 100));
            }
        };
        MuteButton.Click += (_, _) => MuteToggled?.Invoke();
        MicMuteButton.Click += (_, _) => MicMuteToggled?.Invoke();

        AddTile("wifi", "Wi-Fi", "", details: QuickDetail.WiFi);
        AddTile("bluetooth", "Bluetooth", "", details: QuickDetail.Bluetooth);
        AddTile("focus", "Focus", "", details: QuickDetail.None);
        AddTile("battery", "Battery", "", details: QuickDetail.None, opensWindows: true);
        AddTile("display", "Display", "", details: QuickDetail.Display);
        AddTile("power", "Power mode", "\uE7E8", details: QuickDetail.Power);
        DetailBack.Click += (_, _) => CloseDetail();
        DetailAction.Click += (_, _) => QuickDetailRefresh?.Invoke();
        PasswordConnect.Click += (_, _) => SubmitPassword();
        PasswordInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                SubmitPassword();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HidePassword();
                e.Handled = true;
            }
        };
        PasswordInput.PasswordChanged += (_, _) => PasswordHint.Visibility = Vis(PasswordInput.Password.Length == 0);

        SetShortcuts(ControlShortcuts.Default);
        SetBrightness(null, []);
    }

    public void SetVolume(bool available, float volume, bool muted)
    {
        _settingControls = true;
        VolumeSlider.IsEnabled = MuteButton.IsEnabled = available;
        VolumeSlider.Value = Math.Round(volume * 100);
        VolumeText.Text = available ? $"{Math.Round(volume * 100)}%" : "–";
        _settingControls = false;
        MuteButton.Content = muted ? "" : "";
        AutomationProperties.SetName(MuteButton, muted ? "Unmute" : "Mute");
        VolumeSlider.Opacity = muted ? 0.4 : 1;
    }

    public void SetMic(bool available, float level, bool muted)
    {
        _settingControls = true;
        MicSlider.IsEnabled = MicMuteButton.IsEnabled = available;
        MicSlider.Value = Math.Round(level * 100);
        MicText.Text = available ? $"{Math.Round(level * 100)}%" : "–";
        _settingControls = false;
        MicMuteButton.Content = muted ? "" : "";
        AutomationProperties.SetName(MicMuteButton, muted ? "Unmute microphone" : "Mute microphone");
        MicSlider.Opacity = muted ? 0.4 : 1;
    }

    /// <summary>The default output and input devices' names; null while looking, or none.</summary>
    public void SetDeviceNames(string? output, string? input)
    {
        OutputName.Text = output ?? "";
        OutputName.ToolTip = output;
        InputName.Text = input ?? (MicSlider.IsEnabled ? "" : "No microphone");
        InputName.ToolTip = input;
    }

    // Quick tiles

    sealed class QuickTile
    {
        public required Button Button { get; init; }
        public required TextBlock Icon { get; init; }
        public required TextBlock Status { get; init; }
        public required string Glyph { get; init; }
        public required string Name { get; init; }
        public Button? More { get; init; }
        public bool OpensWindows { get; init; }
        public TileState State { get; set; } = TileState.Off;
    }

    void AddTile(string id, string name, string glyph, QuickDetail details, bool opensWindows = false)
    {
        var icon = new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)Resources["Icons"], FontSize = 15, HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(),
        };
        var top = new DockPanel { LastChildFill = true, Height = 22 };
        Button? more = null;
        bool tileOpensDetails = details is QuickDetail.Display or QuickDetail.Power; // Nothing to switch: the tile opens its choices.
        if (details != QuickDetail.None && !tileOpensDetails)
        {
            more = new Button
            {
                Style = (Style)Resources["IconButton"], Content = "", Width = 22, Height = 22, FontSize = 10,
                Margin = new Thickness(0, -2, -6, 0), ToolTip = $"{name} details",
            };
            AutomationProperties.SetName(more, $"{name} details");
            Inner(more, () => OpenDetail(details));
            DockPanel.SetDock(more, System.Windows.Controls.Dock.Right);
            top.Children.Add(more);
        }
        else if (opensWindows)
        {
            var arrow = new TextBlock { Text = "", FontFamily = (FontFamily)Resources["Icons"], FontSize = 9, Opacity = 0.6, Margin = new Thickness(0, 2, -2, 0) };
            DockPanel.SetDock(arrow, System.Windows.Controls.Dock.Right);
            top.Children.Add(arrow);
        }
        top.Children.Add(icon);
        var status = new TextBlock { FontSize = 10, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis };
        var content = new StackPanel();
        content.Children.Add(top);
        content.Children.Add(new TextBlock { Text = name, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        content.Children.Add(status);
        var button = new Button
        {
            Style = (Style)Resources["PillButton"], Content = content, Height = 66, Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 5, 5), HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ToolTipService.SetShowOnDisabled(button, true);
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Click += (_, _) =>
        {
            if (tileOpensDetails)
            {
                OpenDetail(details);
            }
            else
            {
                QuickTileClicked?.Invoke(id);
            }
        };
        var tile = new QuickTile { Button = button, Icon = icon, Status = status, Glyph = glyph, Name = name, More = more, OpensWindows = opensWindows };
        _tiles[id] = tile;
        QuickTiles.Children.Add(button);
        SetTile(id, TileState.Unavailable, "…");
    }

    /// <summary>
    /// Shows a tile's state. On = filled; Unavailable = dimmed and not clickable, <paramref name="why"/>
    /// as its tooltip; Busy = a turning icon until the result comes back.
    /// </summary>
    public void SetTile(string id, TileState state, string status, string? why = null, bool visible = true)
    {
        if (!_tiles.TryGetValue(id, out var t))
        {
            return;
        }
        t.Button.Visibility = Vis(visible);
        t.State = state;
        t.Status.Text = status;
        bool on = state == TileState.On;
        t.Button.Background = on ? _text : _hover;
        t.Button.Foreground = on ? _back : _text;
        if (t.More is { } more)
        {
            more.Foreground = t.Button.Foreground;
            more.IsEnabled = state != TileState.Unavailable;
        }
        t.Button.IsEnabled = state is TileState.On or TileState.Off;
        t.Button.Opacity = state == TileState.Unavailable ? 0.45 : 1;
        t.Button.ToolTip = why ?? (t.OpensWindows ? $"Opens {t.Name} in Windows Settings" : null);
        string spoken = state switch
        {
            TileState.On => "on",
            TileState.Off => "off",
            TileState.Busy => "working",
            _ => "unavailable",
        };
        AutomationProperties.SetName(t.Button, $"{t.Name}, {spoken}, {status}");

        var spin = (RotateTransform)t.Icon.RenderTransform;
        if (state == TileState.Busy)
        {
            t.Icon.Text = "";
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            t.Icon.Text = t.Glyph;
            spin.BeginAnimation(RotateTransform.AngleProperty, null); // No animation runs once the result is in.
        }
    }

    /// <summary>A line under the tiles (a refusal, a missing permission); null hides it.</summary>
    public void SetControlsNote(string? note)
    {
        RadioNote.Text = note ?? "";
        RadioNote.Visibility = Vis(note is not null);
    }

    /// <summary>The shortcut buttons, in the user's order. Each opens Windows and is marked with an arrow.</summary>
    public void SetShortcuts(IEnumerable<string> ids)
    {
        ShortcutTiles.Children.Clear();
        foreach (var s in ids.Select(ControlShortcuts.Find).OfType<ControlShortcut>())
        {
            var grid = new Grid();
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new TextBlock { Text = s.Glyph, FontFamily = (FontFamily)Resources["Icons"], FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = s.Name, FontSize = 9.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            grid.Children.Add(content);
            var tile = new Button
            {
                Style = (Style)Resources["PillButton"],
                Content = grid,
                Height = 50,
                Padding = new Thickness(2),
                Margin = new Thickness(0, 0, 4, 4),
                Opacity = 0.85,
                // Says where it goes: these open Windows, they don't switch anything themselves.
                ToolTip = s.Target.StartsWith("ms-settings:", StringComparison.Ordinal) ? $"Opens {s.Name} in Windows Settings" : $"Opens {s.Name}",
            };
            AutomationProperties.SetName(tile, $"Open {s.Name}");
            tile.Click += (_, _) => SettingsLinkClicked?.Invoke(s.Target);
            ShortcutTiles.Children.Add(tile);
        }
        ShortcutTiles.Visibility = Vis(ShortcutTiles.Children.Count > 0);
        FitShortcuts();
    }

    void ShortcutArea_SizeChanged(object sender, SizeChangedEventArgs e) => FitShortcuts();

    /// <summary>
    /// Sizes the shortcut tiles so all of them fit the space below the quick tiles, without scrolling:
    /// up to 50 px tall in 4 columns; with more shortcuts, more columns and shorter tiles; when space
    /// is very short, icons only (the name stays in the tooltip and for screen readers).
    /// </summary>
    void FitShortcuts()
    {
        int n = ShortcutTiles.Children.Count;
        double height = ShortcutArea.ActualHeight;
        if (n == 0 || height <= 0)
        {
            return;
        }
        const double Gap = 4, Tallest = 50, Shortest = 26, WithLabel = 40;
        int columns = 4;
        double tile = 0;
        for (; columns <= 8; columns++)
        {
            int rows = (n + columns - 1) / columns;
            tile = Math.Min(Tallest, height / rows - Gap);
            if (tile >= WithLabel || columns == 8)
            {
                break;
            }
        }
        columns = Math.Min(columns, 8);
        tile = Math.Max(Shortest, Math.Floor(tile));
        ShortcutTiles.Columns = columns;
        foreach (var child in ShortcutTiles.Children.OfType<Button>())
        {
            child.Height = tile;
            if (child.Content is Grid { Children: [StackPanel { Children: [_, TextBlock label] }] })
            {
                label.Visibility = Vis(tile >= WithLabel - 6);
            }
        }
    }

    // Brightness

    /// <summary>
    /// Displays with adjustable brightness (name, percent; null while they are being looked up),
    /// and connected displays whose brightness can't be changed by apps.
    /// </summary>
    public void SetBrightness(IReadOnlyList<(string Name, int Percent)>? displays, IReadOnlyList<string> fixedDisplays)
    {
        BrightnessRows.Children.Clear();
        if (displays is null)
        {
            BrightnessRows.Children.Add(new TextBlock { Style = (Style)Resources["Small"], Text = "Looking for displays…" });
            return;
        }
        bool named = displays.Count + fixedDisplays.Count > 1;
        for (int i = 0; i < displays.Count; i++)
        {
            int index = i;
            var (name, percent) = displays[i];
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var glyph = new TextBlock { Text = "", FontFamily = (FontFamily)Resources["Icons"], FontSize = 13, Width = 22, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = _text };
            var value = new TextBlock { Style = (Style)Resources["Small"], Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = $"{percent}%" };
            var slider = new Slider { Style = (Style)Resources["Slim"], Value = percent, ToolTip = name };
            AutomationProperties.SetName(slider, $"Brightness of {name}");
            slider.ValueChanged += (_, e) =>
            {
                value.Text = $"{Math.Round(e.NewValue)}%";
                BrightnessChanged?.Invoke(index, (int)Math.Round(e.NewValue));
            };
            DockPanel.SetDock(glyph, System.Windows.Controls.Dock.Left);
            DockPanel.SetDock(value, System.Windows.Controls.Dock.Right);
            row.Children.Add(glyph);
            row.Children.Add(value);
            row.Children.Add(slider);
            if (named)
            {
                var block = new StackPanel { Margin = new Thickness(0, 0, 0, 2) };
                block.Children.Add(new TextBlock { Text = name, Style = (Style)Resources["Small"], FontSize = 10.5 });
                block.Children.Add(row);
                BrightnessRows.Children.Add(block);
            }
            else
            {
                BrightnessRows.Children.Add(row);
            }
        }
        foreach (string name in fixedDisplays)
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            block.Children.Add(new TextBlock { Text = name, Style = (Style)Resources["Small"], FontSize = 10.5 });
            block.Children.Add(new TextBlock
            {
                Style = (Style)Resources["Small"], FontSize = 10, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
                Text = "Not adjustable from apps. Turn on DDC/CI in the monitor's own menu, or use its buttons.",
            });
            BrightnessRows.Children.Add(block);
        }
        if (displays.Count == 0 && fixedDisplays.Count == 0)
        {
            BrightnessRows.Children.Add(new TextBlock { Style = (Style)Resources["Small"], TextWrapping = TextWrapping.Wrap, Text = "No display found." });
        }
    }

    // Details panels

    public void OpenDetail(QuickDetail detail)
    {
        Detail = detail;
        QuickMain.Visibility = Vis(detail == QuickDetail.None);
        QuickDetailPanel.Visibility = Vis(detail != QuickDetail.None);
        HidePassword();
        DetailList.Children.Clear();
        DetailNote.Visibility = Visibility.Collapsed;
        DetailTitle.Text = detail switch
        {
            QuickDetail.WiFi => "Wi-Fi",
            QuickDetail.Bluetooth => "Bluetooth devices",
            QuickDetail.Display => "Display",
            QuickDetail.Power => "Power mode",
            _ => "",
        };
        DetailAction.Content = "Refresh";
        DetailAction.Visibility = Vis(detail is QuickDetail.WiFi or QuickDetail.Bluetooth);
        QuickDetailChanged?.Invoke(detail);
    }

    public void CloseDetail()
    {
        if (Detail != QuickDetail.None)
        {
            OpenDetail(QuickDetail.None);
        }
    }

    void SetDetailNote(string? note)
    {
        DetailNote.Text = note ?? "";
        DetailNote.Visibility = Vis(note is not null);
    }

    public void ShowWiFi(WiFiDetailView v)
    {
        if (Detail != QuickDetail.WiFi)
        {
            return;
        }
        DetailList.Children.Clear();
        DetailAction.IsEnabled = v.Networks is not null && v.RadioOn == true;
        SetDetailNote(v.Note ?? (v.RadioOn == false ? "Wi-Fi is off. Turn it on with the Wi-Fi tile." : v.Networks is null ? "Looking for networks…" : v.Networks.Count == 0 ? "No networks found." : null));
        foreach (var n in v.Networks ?? [])
        {
            string glyph = n.Bars switch { >= 4 => "", 3 => "", 2 => "", _ => "" };
            string sub = n.Connected ? "Connected" : n.Known ? "Saved" : n.Secured ? "Secured" : "Open";
            bool busy = v.BusySsid == n.Ssid;
            var action = new Button
            {
                Style = (Style)Resources["PillButton"], Height = 24, Padding = new Thickness(10, 0, 10, 0), FontSize = 11,
                Content = busy ? (n.Connected ? "Disconnecting…" : "Connecting…") : n.Connected ? "Disconnect" : "Connect",
                IsEnabled = v.BusySsid is null,
            };
            AutomationProperties.SetName(action, $"{action.Content} {n.Ssid}");
            var ssid = n.Ssid;
            if (n.Connected)
            {
                action.Click += (_, _) => WiFiDisconnectRequested?.Invoke();
            }
            else if (n.Secured && !n.Known)
            {
                action.Click += (_, _) => AskPassword(ssid);
            }
            else
            {
                action.Click += (_, _) => WiFiConnectRequested?.Invoke(ssid, null);
            }
            DetailList.Children.Add(DetailRow(glyph, n.Ssid, sub, action, n.Connected));
        }
        if (v.RadioOn != null)
        {
            DetailList.Children.Add(LinkRow("More Wi-Fi settings", "ms-settings:network-wifi"));
        }
    }

    public void ShowBluetooth(IReadOnlyList<BluetoothDeviceInfo>? devices, string? note)
    {
        if (Detail != QuickDetail.Bluetooth)
        {
            return;
        }
        DetailList.Children.Clear();
        DetailAction.IsEnabled = devices is not null;
        SetDetailNote(note ?? (devices is null ? "Looking for paired devices…" : devices.Count == 0 ? "No paired devices." : null));
        foreach (var d in devices ?? [])
        {
            DetailList.Children.Add(DetailRow(d.Connected ? "" : "", d.Name, d.Connected ? "Connected" : "Paired, not connected", null, d.Connected));
        }
        // Windows has no public API that connects a paired device for an app: Windows' own page does it.
        DetailList.Children.Add(LinkRow("Connect or add a device", "ms-settings:bluetooth"));
    }

    public void ShowDisplay(DisplayDetailView v)
    {
        if (Detail != QuickDetail.Display)
        {
            return;
        }
        DetailList.Children.Clear();
        SetDetailNote(v.Note);
        DetailList.Children.Add(new TextBlock { Style = (Style)Resources["Label"], Text = "PROJECT", Margin = new Thickness(0, 0, 0, 4) });
        var modes = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var (mode, name) in new[]
        {
            (Projection.PcScreenOnly, "PC screen only"), (Projection.Duplicate, "Duplicate"),
            (Projection.Extend, "Extend"), (Projection.SecondScreenOnly, "Second screen only"),
        })
        {
            bool current = v.Current == mode;
            var chip = Chip(v.Busy == mode.ToString() ? "Switching…" : name, current, v.Busy is null && !current && v.Possible.Contains(mode));
            var m = mode;
            chip.Click += (_, _) => ProjectionChosen?.Invoke(m);
            if (!v.Possible.Contains(mode) && !current)
            {
                chip.ToolTip = "Needs a second display";
            }
            modes.Children.Add(chip);
        }
        DetailList.Children.Add(modes);
        if (v.Rates is null)
        {
            DetailList.Children.Add(new TextBlock { Style = (Style)Resources["Small"], Text = "Reading refresh rates…" });
        }
        foreach (var r in v.Rates ?? [])
        {
            if (r.Available.Count < 2)
            {
                continue; // One rate: nothing to choose.
            }
            DetailList.Children.Add(new TextBlock
            {
                Style = (Style)Resources["Label"], Text = $"REFRESH RATE · {r.Name.ToUpperInvariant()}",
                Margin = new Thickness(0, 0, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var rates = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (int hz in r.Available)
            {
                bool current = r.Current == hz;
                string key = $"{r.Device}@{hz}";
                var chip = Chip(v.Busy == key ? "…" : $"{hz} Hz", current, v.Busy is null && !current);
                chip.MinWidth = 58;
                var device = r.Device;
                chip.Click += (_, _) => RefreshRateChosen?.Invoke(device, hz);
                rates.Children.Add(chip);
            }
            DetailList.Children.Add(rates);
        }
        // Windows has no API for Night light: its state lives in an undocumented CloudStore blob whose
        // format and place (now one per display) change between Windows builds, so Windows' page switches it.
        DetailList.Children.Add(LinkRow("Night light", "ms-settings:nightlight"));
        DetailList.Children.Add(LinkRow("More display settings", "ms-settings:display"));
    }

    public void ShowPower(PowerDetailView v)
    {
        if (Detail != QuickDetail.Power)
        {
            return;
        }
        DetailList.Children.Clear();
        var reading = v.Reading;
        SetDetailNote(v.Note ?? reading?.Unavailable ?? (reading is null ? "Reading the power mode…" : null));
        if (reading is { Available: true })
        {
            var modes = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var mode in PowerModeOverlays.All)
            {
                bool current = reading.Mode == mode;
                var chip = Chip(v.Busy == mode ? "Switching…" : PowerModeOverlays.Name(mode), current, v.Busy is null && !current);
                chip.HorizontalContentAlignment = HorizontalAlignment.Left;
                chip.Margin = new Thickness(0, 0, 0, 4);
                var m = mode;
                chip.Click += (_, _) => PowerModeChosen?.Invoke(m);
                modes.Children.Add(chip);
            }
            DetailList.Children.Add(modes);
            DetailList.Children.Add(new TextBlock
            {
                Style = (Style)Resources["Small"], FontSize = 10, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
                Text = "Changes the mode for the power source in use now (plugged in or battery).",
            });
        }
        // Also the way out when Windows offers no power modes to apps here.
        DetailList.Children.Add(LinkRow("More power settings", "ms-settings:powersleep"));
    }

    Button Chip(string text, bool selected, bool enabled)
    {
        var chip = new Button
        {
            Style = (Style)Resources["PillButton"], Content = text, Height = 26, FontSize = 11, Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 4, 4), IsEnabled = enabled || selected,
            Background = selected ? _text : _hover, Foreground = selected ? _back : _text,
        };
        chip.Opacity = enabled || selected ? 1 : 0.45;
        ToolTipService.SetShowOnDisabled(chip, true);
        AutomationProperties.SetName(chip, selected ? $"{text}, selected" : text);
        if (selected)
        {
            chip.IsHitTestVisible = false; // Already in effect.
        }
        return chip;
    }

    FrameworkElement DetailRow(string glyph, string title, string sub, Button? action, bool highlight)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent };
        var icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)Resources["Icons"], FontSize = 14, Width = 24, VerticalAlignment = VerticalAlignment.Center, Foreground = highlight ? _accent : _text };
        DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
        row.Children.Add(icon);
        if (action is not null)
        {
            DockPanel.SetDock(action, System.Windows.Controls.Dock.Right);
            row.Children.Add(action);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 6, 4) };
        text.Children.Add(new TextBlock { Text = title, Style = (Style)Resources["Body"], FontSize = 12, FontWeight = highlight ? FontWeights.SemiBold : FontWeights.Normal });
        text.Children.Add(new TextBlock { Text = sub, Style = (Style)Resources["Small"], FontSize = 10 });
        row.Children.Add(text);
        return row;
    }

    /// <summary>A row that opens a Windows page, marked with an arrow so it isn't mistaken for a control.</summary>
    Button LinkRow(string text, string target)
    {
        var content = new DockPanel();
        var arrow = new TextBlock { Text = "", FontFamily = (FontFamily)Resources["Icons"], FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
        DockPanel.SetDock(arrow, System.Windows.Controls.Dock.Right);
        content.Children.Add(arrow);
        content.Children.Add(new TextBlock { Text = text, FontSize = 11 });
        var b = new Button
        {
            Style = (Style)Resources["PillButton"], Content = content, Height = 26, Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(12, 0, 12, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = "Opens Windows Settings",
        };
        AutomationProperties.SetName(b, $"{text} (opens Windows Settings)");
        b.Click += (_, _) => SettingsLinkClicked?.Invoke(target);
        return b;
    }

    void AskPassword(string ssid)
    {
        _passwordSsid = ssid;
        PasswordInput.Password = "";
        PasswordHint.Text = $"Password for {ssid}";
        PasswordHint.Visibility = Visibility.Visible;
        PasswordRow.Visibility = Visibility.Visible;
        PasswordInput.Focus();
    }

    void HidePassword()
    {
        _passwordSsid = null;
        PasswordInput.Password = ""; // Never kept once used or dismissed.
        PasswordRow.Visibility = Visibility.Collapsed;
    }

    void SubmitPassword()
    {
        if (_passwordSsid is { } ssid && PasswordInput.Password.Length > 0)
        {
            string password = PasswordInput.Password;
            HidePassword();
            WiFiConnectRequested?.Invoke(ssid, password);
        }
    }
}
