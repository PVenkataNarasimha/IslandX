using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>The Overview page: status, modules, resources and shortcuts. Measures only while shown.</summary>
public partial class SettingsWindow
{
    readonly DispatcherTimer _resourceTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    SystemMonitor? _overviewMonitor;
    TimeSpan _lastCpu;
    DateTime _lastCpuAt;

    static readonly (string Name, string Glyph, string Page, Func<IslandSettings, bool> On)[] Modules =
    [
        ("Music", "", "PageMusic", s => s.MusicEnabled),
        ("Notifications", "", "PageNotifications", s => s.NotificationsEnabled),
        ("Calendar", "", "PageCalendar", s => s.CalendarEnabled),
        ("Battery alerts", "", "PageBattery", s => s.BatteryActivities),
        ("System monitor", "", "PageSystem", s => s.SystemMonitorEnabled),
        ("Screen time", "", "PageScreenTime", s => s.ScreenTimeEnabled),
        ("Clipboard", "", "PageClipboard", s => s.ClipboardHistoryEnabled),
        ("Dashboard", "", "PageIsland", s => s.DashboardEnabled),
        ("Focus countdown", "", "PageProductivity", s => s.FocusOnIsland),
        ("Weather", "", "PageProductivity", s => s.WeatherEnabled),
        ("Quick controls", "", "PageQuickActions", s => s.ControlsEnabled),
    ];

    void InitOverview(IslandWindow island, string settingsFolder)
    {
        _resourceTimer.Tick += (_, _) => SampleResources();
        Closed += (_, _) => StopOverview();
        OverviewThemesButton.Click += (_, _) => Navigate("PageThemes");
        OverviewDiagnosticsButton.Click += (_, _) => Navigate("PageDiagnostics");
        OverviewAppearanceButton.Click += (_, _) => Navigate("PageAppearance");
        OverviewIslandButton.Click += (_, _) => Navigate("PageIsland");
        OverviewToggleButton.Click += (_, _) => island.ToggleExpanded();
        OverviewFolderButton.Click += (_, _) => Process.Start(new ProcessStartInfo(settingsFolder) { UseShellExecute = true });
    }

    void ShowOverview()
    {
        string version = AppVersion();
        var started = Process.GetCurrentProcess().StartTime;
        var up = DateTime.Now - started;
        OverviewRunInfo.Text = $"Version {version} · {(AppPackage.IsPackaged ? "installed" : "running from a folder")} · up {(up.TotalHours >= 1 ? $"{(int)up.TotalHours} h {up.Minutes} min" : $"{Math.Max(1, up.Minutes)} min")}";

        bool startup = _vm.StartWithWindows;
        OverviewStartup.Text = startup ? "On" : "Off";
        OverviewStartup.Foreground = (Brush)FindResource(startup ? "Ix.Success" : "Ix.TextSecondary");
        OverviewStartupDetail.Text = AppPackage.IsPackaged ? "Windows startup task" : "Run key for this copy";

        var monitors = DisplayMonitors.Enumerate();
        OverviewDisplays.Text = $"{monitors.Count} connected";
        OverviewDisplaysDetail.Text = string.Join("\n", monitors.Select(m => $"{m.Name}{(m.RefreshHz > 1 ? $" · {m.RefreshHz} Hz" : "")}{(m.IsPrimary ? " · primary" : "")}"));

        RenderOverviewModules();
        RenderOverviewSummary();

        if (_overviewMonitor is null)
        {
            _overviewMonitor = new SystemMonitor();
            _overviewMonitor.Sample(); // The first sample only sets the baseline.
            _lastCpu = Process.GetCurrentProcess().TotalProcessorTime;
            _lastCpuAt = DateTime.UtcNow;
            RenderResources(null, null);
            _resourceTimer.Start();
        }
    }

    void StopOverview()
    {
        _resourceTimer.Stop();
        _overviewMonitor?.Dispose();
        _overviewMonitor = null;
    }

    void RenderOverviewModules()
    {
        OverviewModules.Children.Clear();
        foreach (var (name, glyph, page, on) in Modules)
        {
            bool enabled = on(_vm.Settings);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = glyph, Style = (Style)FindResource("Ix.Icon"), FontSize = 14, Width = 24 });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = enabled ? "On" : "Off", FontSize = 11.5, Foreground = (Brush)FindResource(enabled ? "Ix.Success" : "Ix.TextTertiary") });
            row.Children.Add(text);
            var chip = new Button { Style = (Style)FindResource("Ix.Chip"), Content = row, Width = 168 };
            System.Windows.Automation.AutomationProperties.SetName(chip, $"{name}: {(enabled ? "on" : "off")}");
            chip.Click += (_, _) => Navigate(page);
            OverviewModules.Children.Add(chip);
        }
    }

    void RenderOverviewSummary()
    {
        var states = _checks.Select(c => Current(c).State).ToList();
        int working = states.Count(s => s == DiagState.Working);
        int problems = states.Count(s => s is DiagState.Error or DiagState.Unavailable);
        int untested = states.Count(s => s == DiagState.NotTested);
        OverviewDiagnostics.Text = $"{working} working";
        OverviewDiagnostics.Foreground = (Brush)FindResource(working > 0 ? "Ix.Success" : "Ix.TextSecondary");
        OverviewDiagnosticsDetail.Text = $"{problems} unavailable or failing · {untested} not tested";
    }

    void SampleResources()
    {
        if (_overviewMonitor is null || !PageOverview.IsVisible)
        {
            StopOverview();
            return;
        }
        var system = _overviewMonitor.Sample();
        var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var now = DateTime.UtcNow;
        double own = (cpu - _lastCpu).TotalMilliseconds / Math.Max(1, (now - _lastCpuAt).TotalMilliseconds) / Environment.ProcessorCount * 100;
        (_lastCpu, _lastCpuAt) = (cpu, now);
        RenderResources(system, (own, process.PrivateMemorySize64 / 1024.0 / 1024));
    }

    void RenderResources(SystemSample? system, (double Cpu, double MemoryMb)? own)
    {
        OverviewResources.Children.Clear();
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
        OverviewResources.Children.Add(panel);
    }
}
