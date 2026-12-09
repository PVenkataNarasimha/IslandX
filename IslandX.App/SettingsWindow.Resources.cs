using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>The resource meter on the Troubleshooting page, which measures only while that page is shown.</summary>
public partial class SettingsWindow
{
    readonly DispatcherTimer _resourceTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    SystemMonitor? _resourceMonitor;
    TimeSpan _lastCpu;
    DateTime _lastCpuAt;

    void InitResources()
    {
        _resourceTimer.Tick += (_, _) => SampleResources();
        Closed += (_, _) => StopResources();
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
