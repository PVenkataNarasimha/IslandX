using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux.Pages;

/// <summary>The System page: processor, memory, disk and network, each with its last minute. It measures only while it is open.</summary>
sealed class SystemPage : UserControl
{
    sealed record Part(TextBlock Value, TextBlock Detail, Sparkline Line);

    readonly Ui _ui;
    readonly Part _cpu, _memory, _disk, _network;
    SystemMonitor _monitor = new();

    public SystemPage(Ui ui)
    {
        _ui = ui;
        var grid = new Grid { ColumnDefinitions = new("*,12,*"), RowDefinitions = new("*,12,*") };
        _cpu = AddPart(grid, 0, 0, "Processor", 100);
        _memory = AddPart(grid, 0, 2, "Memory", 100);
        _disk = AddPart(grid, 2, 0, "Disk", 100);
        _network = AddPart(grid, 2, 2, "Network", null);
        Content = grid;
    }

    Part AddPart(Grid grid, int row, int column, string name, double? most)
    {
        var title = _ui.Label(12, _ui.Secondary);
        title.Text = name;
        var part = new Part(_ui.Label(24, _ui.Text, FontWeight.SemiBold), _ui.Label(12, _ui.Secondary), new Sparkline { Line = _ui.Accent, Most = most });
        part.Detail.VerticalAlignment = VerticalAlignment.Bottom;
        part.Detail.Margin = new Thickness(0, 0, 0, 4);
        DockPanel.SetDock(title, Dock.Top);
        var numbers = new DockPanel { Children = { part.Value, part.Detail } };
        part.Detail.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(numbers, Dock.Top);
        var card = _ui.Card(new DockPanel { Children = { title, numbers, part.Line } });
        card.Padding = new Thickness(14, 10);
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        grid.Children.Add(card);
        return part;
    }

    /// <summary>Starts over: what happened while the page was closed isn't in the lines.</summary>
    public void Enter()
    {
        _monitor = new SystemMonitor();
        foreach (var part in new[] { _cpu, _memory, _disk, _network })
        {
            part.Line.Clear();
        }
        Tick();
    }

    /// <summary>Called every second while the page is open.</summary>
    public void Tick()
    {
        var s = _monitor.Read();
        Show(_cpu, SystemStats.FormatPercent(s.Cpu), s.Gpu is null ? "" : $"Graphics {SystemStats.FormatPercent(s.Gpu)}", s.Cpu);
        Show(_memory, SystemStats.FormatPercent(s.Memory), string.Create(CultureInfo.CurrentCulture, $"{s.MemoryUsedGb:0.0} of {s.MemoryTotalGb:0.0} GB"), s.Memory);
        Show(_disk, SystemStats.FormatPercent(s.Disk), "busy", s.Disk);
        Show(_network, "↓ " + SystemStats.FormatRate(s.DownBytesPerSecond), "↑ " + SystemStats.FormatRate(s.UpBytesPerSecond), s.DownBytesPerSecond + s.UpBytesPerSecond);
    }

    static void Show(Part part, string value, string detail, double? level)
    {
        part.Value.Text = value;
        part.Detail.Text = detail;
        if (level is { } v)
        {
            part.Line.Add(v);
        }
    }
}

/// <summary>The last minute of a number as a line, newest at the right.</summary>
sealed class Sparkline : Control
{
    const int Points = 60;

    readonly Queue<double> _values = [];

    public IBrush Line { get; init; } = Brushes.White;

    /// <summary>The value at the top; null fits the line to its own highest (but a trickle stays at the bottom).</summary>
    public double? Most { get; init; }

    public void Add(double value)
    {
        _values.Enqueue(value);
        if (_values.Count > Points)
        {
            _values.Dequeue();
        }
        InvalidateVisual();
    }

    public void Clear()
    {
        _values.Clear();
        InvalidateVisual();
    }

    public override void Render(DrawingContext c)
    {
        if (_values.Count < 2 || Bounds.Height < 4)
        {
            return;
        }
        double most = Most ?? Math.Max(50_000, _values.Max()), step = Bounds.Width / (Points - 1), h = Bounds.Height - 2;
        double x = Bounds.Width - (_values.Count - 1) * step, left = x;
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var l = line.Open())
        using (var a = area.Open())
        {
            bool first = true;
            a.BeginFigure(new Point(left, Bounds.Height), isFilled: true);
            foreach (double v in _values)
            {
                var p = new Point(x, 1 + h * (1 - Math.Clamp(v / most, 0, 1)));
                if (first)
                {
                    l.BeginFigure(p, isFilled: false);
                }
                else
                {
                    l.LineTo(p);
                }
                a.LineTo(p);
                first = false;
                x += step;
            }
            l.EndFigure(false);
            a.LineTo(new Point(Bounds.Width, Bounds.Height));
            a.EndFigure(true);
        }
        using (c.PushOpacity(0.18))
        {
            c.DrawGeometry(Line, null, area);
        }
        c.DrawGeometry(null, new Pen(Line, 1.6, lineJoin: PenLineJoin.Round), line);
    }
}
