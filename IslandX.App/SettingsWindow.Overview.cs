using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// The Overview page (status, version and updates, theme, startup, modules) and the
/// resource meter on the Diagnostics page, which measures only while that page is shown.
/// </summary>
public partial class SettingsWindow
{
    readonly DispatcherTimer _resourceTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    SystemMonitor? _resourceMonitor;
    TimeSpan _lastCpu;
    DateTime _lastCpuAt;

    static readonly (string Name, string Glyph, string Page, Func<IslandSettings, bool> On)[] Modules =
    [
        ("Music", "", "PageMusic", s => s.MusicEnabled),
        ("Notifications", "", "PageNotifications", s => s.NotificationsEnabled),
        ("Control Center", "", "PageControlCenter", s => s.ControlsEnabled),
        ("System monitor", "", "PageSystem", s => s.SystemMonitorEnabled),
        ("Battery alerts", "", "PageBattery", s => s.BatteryActivities),
        ("Clipboard", "", "PageClipboard", s => s.ClipboardHistoryEnabled),
        ("Calendar", "", "PageProductivity", s => s.CalendarEnabled),
        ("Screen time", "", "PageProductivity", s => s.ScreenTimeEnabled),
        ("Weather", "", "PageProductivity", s => s.WeatherEnabled),
    ];

    void InitOverview()
    {
        _resourceTimer.Tick += (_, _) => SampleResources();
        Closed += (_, _) => StopResources();
        OverviewVersionTile.Click += (_, _) => Navigate("PageUpdates");
        OverviewThemeTile.Click += (_, _) => Navigate("PageAppearance");
        OverviewStartupTile.Click += (_, _) => Navigate("PageStartup");
    }

    void ShowOverview()
    {
        var up = DateTime.Now - Process.GetCurrentProcess().StartTime;
        OverviewRunInfo.Text = $"{(AppPackage.IsPackaged ? "Installed" : "Running from a folder")} · running for {(up.TotalHours >= 1 ? $"{(int)up.TotalHours} h {up.Minutes} min" : $"{Math.Max(1, up.Minutes)} min")}";

        bool startup = _vm.StartWithWindows;
        OverviewStartup.Text = startup ? "On" : "Off";
        OverviewStartup.Foreground = (Brush)FindResource(startup ? "Ix.Success" : "Ix.TextSecondary");
        OverviewStartupDetail.Text = "Start with Windows";

        RenderOverviewModules();
        RenderOverviewUpdate();
    }

    void RenderOverviewModules()
    {
        OverviewModules.Children.Clear();
        int on = 0;
        foreach (var (name, glyph, page, isOn) in Modules)
        {
            bool enabled = isOn(_vm.Settings);
            on += enabled ? 1 : 0;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = glyph, Style = (Style)FindResource("Ix.Icon"), FontSize = 14, Width = 24 });
            row.Children.Add(new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new Ellipse
            {
                Width = 6, Height = 6, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = (Brush)FindResource(enabled ? "Ix.Success" : "Ix.TextTertiary"),
            });
            var chip = new Button { Style = (Style)FindResource("Ix.Chip"), Content = row, Margin = new Thickness(0, 0, 8, 8), Opacity = enabled ? 1 : 0.6 };
            System.Windows.Automation.AutomationProperties.SetName(chip, $"{name}: {(enabled ? "on" : "off")}");
            chip.Click += (_, _) => Navigate(page);
            OverviewModules.Children.Add(chip);
        }
        OverviewModuleCount.Text = $"{on} of {Modules.Length} on";
    }

    // Resources (Diagnostics page)

    void StartResources()
    {
        if (_resourceMonitor is not null)
        {
            return;
        }
        _resourceMonitor = new SystemMonitor();
        _resourceMonitor.Sample(); // The first sample only sets the baseline.
        _lastCpu = Process.GetCurrentProcess().TotalProcessorTime;
        _lastCpuAt = DateTime.UtcNow;
        RenderResources(null, null);
        _resourceTimer.Start();
    }

    void StopResources()
    {
        _resourceTimer.Stop();
        _resourceMonitor?.Dispose();
        _resourceMonitor = null;
    }

    void SampleResources()
    {
        if (_resourceMonitor is null || !PageDiagnostics.IsVisible || WindowState == WindowState.Minimized)
        {
            StopResources();
            return;
        }
        var system = _resourceMonitor.Sample();
        var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var now = DateTime.UtcNow;
        double own = (cpu - _lastCpu).TotalMilliseconds / Math.Max(1, (now - _lastCpuAt).TotalMilliseconds) / Environment.ProcessorCount * 100;
        (_lastCpu, _lastCpuAt) = (cpu, now);
        RenderResources(system, (own, process.PrivateMemorySize64 / 1024.0 / 1024));
    }

    void RenderResources(SystemSample? system, (double Cpu, double MemoryMb)? own)
    {
        DiagnosticsResources.Children.Clear();
        AddResource("IslandX memory", own is { } a ? $"{a.MemoryMb:0} MB" : "…");
        AddResource("IslandX CPU", own is { } b ? $"{b.Cpu:0.0} %" : "…");
        AddResource("PC CPU", system is null ? "…" : SystemStats.FormatPercent(system.Cpu));
        AddResource("PC memory", system is null ? "…" : SystemStats.FormatPercent(system.Memory));
    }

    void AddResource(string label, string value)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        panel.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), Style = (Style)FindResource("Ix.Eyebrow") });
        panel.Children.Add(new TextBlock { Text = value, FontFamily = (FontFamily)FindResource("Ix.Display"), FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
        DiagnosticsResources.Children.Add(panel);
    }
}
