using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux.Pages;

/// <summary>
/// The Controls page: switches for Wi-Fi, Bluetooth, airplane mode and Night Light, the screen's brightness, the
/// microphone, the power mode, and the Wi-Fi networks, Bluetooth devices or the screens' refresh rate and arrangement.
/// What this PC doesn't have isn't shown.
/// A switch shows its new state once Ubuntu tells it, never before.
/// </summary>
sealed class ControlsPage : UserControl
{
    /// <summary>A big button that is on or off, with a word on its state.</summary>
    sealed class Tile
    {
        readonly Ui _ui;
        readonly Avalonia.Controls.Shapes.Path _icon;
        readonly TextBlock _name, _state;

        public Button Button { get; }
        public bool IsOn { get; private set; }

        public Tile(Ui ui, string icon, string name, Action<bool> turn)
        {
            _ui = ui;
            _icon = Ui.Icon(icon, ui.Text, 18);
            _icon.Height = 18;
            _name = ui.Label(12, ui.Text, FontWeight.Medium);
            _name.Text = name;
            // Four tiles in a row: a longer name ("Night Light") takes a second line rather than losing its end.
            _name.TextWrapping = TextWrapping.WrapWithOverflow;
            _name.TextAlignment = TextAlignment.Center;
            _name.MaxLines = 2;
            _state = ui.Label(11, ui.Text);
            _name.HorizontalAlignment = _state.HorizontalAlignment = HorizontalAlignment.Center;
            Button = ui.Plain(new StackPanel { Spacing = 2, Children = { _icon, _name, _state } }, name, () => turn(!IsOn));
            Button.CornerRadius = new CornerRadius(18);
            Button.Padding = new Thickness(6, 0);
            Button.HorizontalAlignment = HorizontalAlignment.Stretch;
            Button.VerticalAlignment = VerticalAlignment.Stretch;
            Button.IsVisible = false;
        }

        /// <param name="on">Null when this PC has none.</param>
        public void Show(bool? on, string state)
        {
            Button.IsVisible = on is not null;
            IsOn = on == true;
            _ui.Fill(Button, IsOn);
            _icon.Fill = _name.Foreground = _state.Foreground = IsOn ? _ui.Back : _ui.Text;
            _state.Text = state;
            AutomationProperties.SetName(Button, $"{_name.Text}: {state}");
        }

        public void Wait(string state) => _state.Text = state;
    }

    /// <summary>One line of the list: what it is called, a word on it, and what a click does.</summary>
    sealed record Line(string Name, string Detail, object Item);

    /// <summary>A refresh rate to give one screen.</summary>
    sealed record Rate(string Connector, string ModeId);

    enum Shown { Wifi, Bluetooth, Display }

    readonly Ui _ui;
    readonly Machine _machine;
    readonly Action<string> _openSettings;
    readonly Tile _wifi, _bluetooth, _airplane, _night;
    readonly LevelRow _brightness, _microphone;
    readonly StackPanel _powerRow;
    readonly Border _levels;
    readonly Button _wifiTab, _bluetoothTab, _displayTab, _scan;
    readonly StackPanel _list = new() { Spacing = 4 };
    readonly TextBlock _note;

    WifiState? _wifiState;
    IReadOnlyList<WifiNetwork> _networks = [];
    IReadOnlyList<string> _modes = [];
    IReadOnlyList<Line> _lines = [];
    DisplayState? _displays;
    Shown _shows;
    bool _reading, _again, _busy;

    /// <param name="openSettings">Opens a page of the system's settings: wifi or bluetooth.</param>
    public ControlsPage(Ui ui, Machine machine, Action<string> openSettings)
    {
        (_ui, _machine, _openSettings) = (ui, machine, openSettings);

        _wifi = new(ui, Icons.Wifi, "Wi-Fi", on => Switch(_wifi!, on, () => Network.SetWifiAsync(on)));
        _bluetooth = new(ui, Icons.Bluetooth, "Bluetooth", on => Switch(_bluetooth!, on, () => machine.Bluetooth.SetOnAsync(on)));
        _airplane = new(ui, Icons.Plane, "Airplane", on => Switch(_airplane!, on, () => machine.Radios.SetAirplaneModeAsync(on)));
        _night = new(ui, Icons.Moon, "Night Light", on => Switch(_night!, on, () => NightLight.SetAsync(on)));
        var tiles = new UniformGrid { Rows = 1, ColumnSpacing = 8, Height = 78, Children = { _wifi.Button, _bluetooth.Button, _airplane.Button, _night.Button } };

        _brightness = new(ui, Icons.Sun, "Brightness", machine.Screen.Set);
        _microphone = new(ui, Icons.Microphone, "Microphone", machine.Microphone.Set, machine.Microphone.ToggleMute, Icons.MicrophoneOff);
        machine.Microphone.Changed += OnMicrophone;
        _powerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Height = 32 };
        _levels = ui.Card(new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { _brightness, _microphone, _powerRow } });
        _levels.Padding = new Thickness(12, 10);

        _wifiTab = ui.TextButton("Wi-Fi", () => ShowList(Shown.Wifi), small: true);
        _bluetoothTab = ui.TextButton("Bluetooth", () => ShowList(Shown.Bluetooth), small: true);
        _displayTab = ui.TextButton("Display", () => ShowList(Shown.Display), small: true);
        _scan = ui.IconButton(Icons.Reset, "Look for networks", () => ReadNetworks(scan: true), 28);
        var settings = ui.IconButton(Icons.Sliders, $"Open {Os.Name}'s settings", () => openSettings(_shows switch { Shown.Bluetooth => "bluetooth", Shown.Display => "display", _ => "wifi" }), 28);
        var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _scan, settings } };
        DockPanel.SetDock(end, Dock.Right);
        var header = new DockPanel
        {
            LastChildFill = false,
            Margin = new Thickness(0, 0, 0, 8),
            Children = { end, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _wifiTab, _bluetoothTab, _displayTab } } },
        };
        DockPanel.SetDock(header, Dock.Top);
        _note = ui.Label(12, ui.Secondary);
        _note.TextWrapping = TextWrapping.WrapWithOverflow;
        _note.MaxLines = 3;
        _note.Margin = new Thickness(4, 8, 4, 0);
        DockPanel.SetDock(_note, Dock.Bottom);
        var list = ui.Card(new DockPanel { Children = { header, _note, new ScrollViewer { Content = _list } } });
        list.Padding = new Thickness(12);

        Grid.SetRow(_levels, 2);
        Grid.SetColumn(list, 2);
        Grid.SetRowSpan(list, 3);
        Content = new Grid { ColumnDefinitions = new("*,12,*"), RowDefinitions = new("Auto,12,*"), Children = { tiles, _levels, list } };
    }

    /// <summary>The page was opened: read everything, and look for networks.</summary>
    public async void Enter()
    {
        Say("");
        ShowLevels();
        _ = _machine.Microphone.ReadAsync();
        _machine.Look();
        await ReadAsync();
        ReadNetworks(scan: true);
    }

    /// <summary>A new theme made another page: let go of this one.</summary>
    public void Leave() => _machine.Microphone.Changed -= OnMicrophone;

    /// <summary>Something changed while the page is open.</summary>
    public async void Refresh()
    {
        _again = true;
        if (_reading)
        {
            return;
        }
        _reading = true;
        while (_again)
        {
            await Task.Delay(250); // The network changes in several steps.
            _again = false;
            await ReadAsync();
            ReadNetworks(scan: false);
        }
        _reading = false;
    }

    async Task ReadAsync()
    {
        ShowLevels();
        if (!_busy) // Else the switch being turned would jump back for a moment.
        {
            var b = _machine.Bluetooth.Current;
            var connected = b?.Devices.Where(d => d.Connected).ToList();
            _bluetooth.Show(b?.On, b?.On != true ? "Off" : connected!.Count switch { 0 => "On", 1 => connected[0].Name, int n => $"{n} devices" });
        }
        bool? airplane = await _machine.Radios.AirplaneModeAsync();
        _wifiState = await Network.WifiAsync();
        if (!_busy)
        {
            _airplane.Show(airplane, airplane == true ? "On" : "Off");
            _wifi.Show(_wifiState?.On, _wifiState switch { null or { On: false } => "Off", { Connected: "" } => "On", { Connected: var name } => name });
        }
        bool? night = await NightLight.IsOnAsync();
        if (!_busy)
        {
            _night.Show(night, night == true ? "On" : "Off");
        }
        _displays = await _machine.Displays.ReadAsync();
        ShowModes(await _machine.Power.ReadAsync());
        _levels.IsVisible = _brightness.IsVisible || _microphone.IsVisible || _powerRow.IsVisible;
        ShowList(_shows);
    }

    async void ReadNetworks(bool scan)
    {
        if (_wifiState is not { On: true })
        {
            _networks = [];
        }
        else
        {
            _networks = await Network.NetworksAsync(scan: false);
            if (scan)
            {
                ShowList(_shows);
                _scan.IsEnabled = false;
                _networks = await Network.NetworksAsync(scan: true);
                _scan.IsEnabled = true;
            }
        }
        ShowList(_shows);
    }

    // Levels and power

    void OnMicrophone(bool external) => ShowLevels();

    void ShowLevels()
    {
        _brightness.Show(_machine.Screen.Percent);
        _microphone.Show(_machine.Microphone.Level, _machine.Microphone.Muted);
    }

    void ShowModes((string Current, IReadOnlyList<string> All)? power)
    {
        _powerRow.IsVisible = power is not null;
        if (power is not var (current, all))
        {
            return;
        }
        if (!all.SequenceEqual(_modes))
        {
            _modes = all;
            _powerRow.Children.Clear();
            foreach (string mode in all)
            {
                // As the system's settings call them, shorter.
                string name = mode switch { "power-saver" => "Saver", "balanced" => "Balanced", "performance" => "Performance", _ => mode };
                _powerRow.Children.Add(_ui.TextButton(name, () => SetMode(mode), small: true));
            }
        }
        for (int i = 0; i < all.Count; i++)
        {
            _ui.Mark((Button)_powerRow.Children[i], all[i] == current);
        }
    }

    async void SetMode(string mode)
    {
        Say(await _machine.Power.SetAsync(mode));
        Refresh();
    }

    async void Switch(Tile tile, bool on, Func<Task<string?>> work)
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        Say("");
        tile.Wait(on ? "Turning on…" : "Turning off…");
        Say(await work());
        _busy = false;
        Refresh();
    }

    // The list

    void ShowList(Shown shows)
    {
        var b = _machine.Bluetooth.Current;
        if (shows == Shown.Wifi && _wifiState is null && b is not null)
        {
            shows = Shown.Bluetooth; // No Wi-Fi here, so no button to pick it either.
        }
        _shows = shows;
        _wifiTab.IsVisible = _wifiState is not null;
        _bluetoothTab.IsVisible = b is not null;
        _displayTab.IsVisible = DisplayLines().Count > 0;
        _ui.Mark(_wifiTab, shows == Shown.Wifi);
        _ui.Mark(_bluetoothTab, shows == Shown.Bluetooth);
        _ui.Mark(_displayTab, shows == Shown.Display);
        _scan.IsVisible = Os.ListsNetworks && shows == Shown.Wifi && _wifiState is { On: true };

        IReadOnlyList<Line> lines = shows switch
        {
            Shown.Bluetooth => b is { On: true } ? [.. b.Devices.Select(d => new Line(d.Name, !d.Connected ? "" : d.Battery is { } p ? $"Connected · {p}%" : "Connected", d))] : [],
            Shown.Display => DisplayLines(),
            _ => [.. _networks.Select(n => new Line(n.Name, n.Connected ? "Connected" : n.IsReady ? $"{n.Signal}%" : $"Password · {n.Signal}%", n))],
        };
        string empty = shows switch
        {
            Shown.Bluetooth => b switch { null => $"No Bluetooth on this {Os.Computer}.", { On: false } => "Bluetooth is off.", _ => $"No paired devices. Pair one in {Os.Name}'s settings." },
            Shown.Display => "Nothing to change on this screen.",
            _ => _wifiState switch { null => $"No Wi-Fi on this {Os.Computer}.", { On: false } => "Wi-Fi is off.", _ => Os.ListsNetworks ? "Looking for networks…" : $"Choose a network in {Os.Name}'s settings: the button above." },
        };
        if (lines.Count > 0 && lines.SequenceEqual(_lines))
        {
            return; // The same: leave it as it is under the mouse.
        }
        _lines = lines;
        _list.Children.Clear();
        foreach (var line in lines)
        {
            var name = _ui.Label(13, _ui.Text);
            name.Text = line.Name;
            var detail = _ui.Label(12, _ui.Secondary);
            detail.Text = line.Detail;
            detail.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(detail, Dock.Right);
            var row = _ui.Plain(new DockPanel { Children = { detail, name } }, $"{line.Name} {line.Detail}", () => Pick(line.Item));
            row.Height = 32;
            row.Padding = new Thickness(10, 0);
            row.CornerRadius = new CornerRadius(10);
            row.HorizontalAlignment = HorizontalAlignment.Stretch;
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _list.Children.Add(row);
        }
        if (lines.Count == 0)
        {
            var text = _ui.Label(13, _ui.Secondary);
            text.Text = empty;
            text.TextWrapping = TextWrapping.WrapWithOverflow;
            text.Margin = new Thickness(4, 6);
            _list.Children.Add(text);
        }
    }

    /// <summary>Each screen's refresh rates, then how several screens are arranged (as Windows' Win+P).</summary>
    IReadOnlyList<Line> DisplayLines()
    {
        if (_displays is not { } state)
        {
            return [];
        }
        List<Line> lines = [];
        bool several = state.Outputs.Count > 1;
        foreach (var output in state.Outputs)
        {
            var rates = LinuxDisplays.RefreshRates(output);
            if (rates.Count < 2)
            {
                continue; // One rate: nothing to choose.
            }
            lines.AddRange(rates.Select(r => new Line($"{r.Hertz} Hz", (r.IsCurrent, several) switch
            {
                (true, true) => $"{output.Name} · Now",
                (true, false) => "Now",
                (false, true) => output.Name,
                _ => "",
            }, r.IsCurrent ? (object)output : new Rate(output.Connector, r.ModeId))));
        }
        var now = LinuxDisplays.ArrangementOf(state);
        lines.AddRange(LinuxDisplays.Arrangements(state).Select(a => new Line(LinuxDisplays.Name(a), a == now ? "Now" : "", a)));
        return lines;
    }

    async void Pick(object item)
    {
        if (_busy || item is WifiNetwork { Connected: true } or DisplayOutput || (item is DisplayArrangement a && a == LinuxDisplays.ArrangementOf(_displays!)))
        {
            return;
        }
        if (item is WifiNetwork { IsReady: false })
        {
            _openSettings("wifi"); // The system asks for the password itself.
            return;
        }
        _busy = true;
        switch (item)
        {
            case WifiNetwork n:
                Say($"Connecting to {n.Name}…");
                Say(await Network.ConnectAsync(n));
                break;
            case BluetoothDevice d:
                Say(d.Connected ? $"Disconnecting {d.Name}…" : $"Connecting to {d.Name}…");
                Say(await _machine.Bluetooth.SetConnectedAsync(d, !d.Connected) is null ? null
                    : d.Connected ? $"{d.Name} didn't disconnect." : $"{d.Name} didn't answer. Is it on and near?");
                break;
            case Rate r when _displays is { } state:
                Say(await _machine.Displays.ApplyAsync(state, LinuxDisplays.WithMode(state, r.Connector, r.ModeId)));
                break;
            case DisplayArrangement arrangement when _displays is { } state && LinuxDisplays.Arrange(state, arrangement) is { } places:
                Say($"{LinuxDisplays.Name(arrangement)}…");
                Say(await _machine.Displays.ApplyAsync(state, places));
                break;
        }
        _busy = false;
        Refresh();
    }

    /// <summary>A line under the list: what is being done, or why it didn't work. Null or empty: nothing to say.</summary>
    void Say(string? text)
    {
        const string Prefix = "Error: "; // nmcli's.
        _note.IsVisible = !string.IsNullOrEmpty(text);
        _note.Text = text?.StartsWith(Prefix, StringComparison.Ordinal) == true ? text[Prefix.Length..] : text;
    }
}
