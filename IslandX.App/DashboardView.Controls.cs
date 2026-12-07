using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IslandX.Core;
using Windows.Devices.Radios;

namespace IslandX.App;

/// <summary>
/// The Controls page: sound, microphone, brightness, Wi-Fi and Bluetooth switches,
/// and shortcuts to Windows pages for what Windows gives apps no switch for.
/// </summary>
public partial class DashboardView
{
    bool _settingControls; // Set while code moves a slider, so it isn't reported as the user's change.

    /// <summary>The user moved the volume slider (0..1).</summary>
    public event Action<float>? VolumeChanged;
    public event Action? MuteToggled;

    /// <summary>The user moved the microphone slider (0..1).</summary>
    public event Action<float>? MicChanged;
    public event Action? MicMuteToggled;

    /// <summary>The user moved a brightness slider: display index, percent.</summary>
    public event Action<int, int>? BrightnessChanged;

    public event Action<RadioKind>? RadioToggled;

    /// <summary>An ms-settings: page or a program to open.</summary>
    public event Action<string>? SettingsLinkClicked;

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
        SetShortcuts(ControlShortcuts.Default);
        SetBrightness(null);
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
        MicMuteButton.Content = muted ? "" : "";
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

    /// <summary>The shortcut buttons, in the user's order.</summary>
    public void SetShortcuts(IEnumerable<string> ids)
    {
        ShortcutTiles.Children.Clear();
        foreach (var s in ids.Select(ControlShortcuts.Find).OfType<ControlShortcut>())
        {
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new TextBlock { Text = s.Glyph, FontFamily = (System.Windows.Media.FontFamily)Resources["Icons"], FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = s.Name, FontSize = 10, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            var tile = new Button
            {
                Style = (Style)Resources["PillButton"],
                Content = content,
                Height = 58,
                Padding = new Thickness(2),
                Margin = new Thickness(0, 0, 4, 4),
                // Says where it goes: these open Windows, they don't switch anything themselves.
                ToolTip = s.Target.StartsWith("ms-settings:", StringComparison.Ordinal) ? $"Opens {s.Name} in Windows Settings" : $"Opens {s.Name}",
            };
            AutomationProperties.SetName(tile, $"Open {s.Name}");
            tile.Click += (_, _) => SettingsLinkClicked?.Invoke(s.Target);
            ShortcutTiles.Children.Add(tile);
        }
    }

    /// <summary>Displays with adjustable brightness (name, percent); null while they are being looked up.</summary>
    public void SetBrightness(IReadOnlyList<(string Name, int Percent)>? displays)
    {
        BrightnessRows.Children.Clear();
        if (displays is null || displays.Count == 0)
        {
            BrightnessRows.Children.Add(new TextBlock
            {
                Style = (Style)Resources["Small"],
                TextWrapping = TextWrapping.Wrap,
                Text = displays is null ? "Looking for displays…" : "No display here lets apps change its brightness. External monitors need DDC/CI turned on in their own menu.",
            });
            return;
        }
        for (int i = 0; i < displays.Count; i++)
        {
            int index = i;
            var (name, percent) = displays[i];
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var glyph = new TextBlock { Text = "", FontFamily = (System.Windows.Media.FontFamily)Resources["Icons"], FontSize = 13, Width = 22, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = _text };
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
            if (displays.Count > 1)
            {
                var named = new StackPanel { Margin = new Thickness(0, 0, 0, 2) };
                named.Children.Add(new TextBlock { Text = name, Style = (Style)Resources["Small"], FontSize = 10.5 });
                named.Children.Add(row);
                BrightnessRows.Children.Add(named);
            }
            else
            {
                BrightnessRows.Children.Add(row);
            }
        }
    }

    /// <summary>Wi-Fi and Bluetooth switches turned off in settings: only the shortcuts show.</summary>
    public void HideRadios()
    {
        RadioTiles.Children.Clear();
        RadioNote.Visibility = Visibility.Collapsed;
    }

    /// <summary>Null state: the PC has no such radio (its tile is left out). <paramref name="note"/> explains a refusal.</summary>
    public void SetRadios(bool? wifi, bool? bluetooth, string? note)
    {
        RadioTiles.Children.Clear();
        AddRadio(RadioKind.WiFi, "Wi-Fi", "", wifi);
        AddRadio(RadioKind.Bluetooth, "Bluetooth", "", bluetooth);
        if (RadioTiles.Children.Count == 0)
        {
            note ??= "No Wi-Fi or Bluetooth radio found.";
        }
        RadioNote.Text = note ?? "";
        RadioNote.Visibility = Vis(note is not null);
    }

    void AddRadio(RadioKind kind, string name, string glyph, bool? on)
    {
        if (on is null)
        {
            return;
        }
        // A real switch (Windows.Devices.Radios): filled when on.
        var content = new DockPanel();
        var icon = new TextBlock { Text = glyph, FontFamily = (System.Windows.Media.FontFamily)Resources["Icons"], FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = on.Value ? "On" : "Off", FontSize = 10.5, Opacity = 0.75 });
        content.Children.Add(icon);
        content.Children.Add(text);
        var tile = new Button { Style = (Style)Resources["PillButton"], Content = content, Height = 44, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 4, 6), HorizontalContentAlignment = HorizontalAlignment.Left };
        tile.Background = on.Value ? _text : _hover;
        tile.Foreground = on.Value ? _back : _text;
        AutomationProperties.SetName(tile, $"{name} {(on.Value ? "on" : "off")}");
        tile.Click += (_, _) => RadioToggled?.Invoke(kind);
        RadioTiles.Children.Add(tile);
    }
}
