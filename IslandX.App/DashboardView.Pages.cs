using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The Weather page, the Units converter, and the System page's history lines.</summary>
public partial class DashboardView
{
    /// <summary>The weather page changed the city or the unit.</summary>
    public event Action<Action<IslandSettings>>? WeatherEdit;

    void InitPages()
    {
        ThirdTile.Click += (_, _) =>
        {
            if (WeatherContent.Visibility == Visibility.Visible)
            {
                ShowPage(DashPage.Weather);
            }
        };
        WeatherCityBox.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                // A city typed here turns the weather on (it showed "Loading…" for ever while off).
                string city = WeatherCityBox.Text.Trim();
                WeatherEdit?.Invoke(s =>
                {
                    s.WeatherCity = city;
                    s.WeatherEnabled = city.Length > 0;
                });
            }
        };
        WeatherC.Click += (_, _) => WeatherEdit?.Invoke(s => s.TemperatureUnit = TemperatureUnit.Celsius);
        WeatherF.Click += (_, _) => WeatherEdit?.Invoke(s => s.TemperatureUnit = TemperatureUnit.Fahrenheit);
        WeatherCurve.SizeChanged += (_, _) => DrawWeatherCurve();
        InitUnits();
        SysSpark.SizeChanged += (_, _) => DrawSpark();
    }

    // Weather

    WeatherNow? _weatherShown;

    public void SetWeatherPage(WeatherNow? w, string? error, string city, TemperatureUnit unit)
    {
        _weatherShown = w;
        if (!WeatherCityBox.IsKeyboardFocused)
        {
            WeatherCityBox.Text = city;
        }
        bool f = w?.Fahrenheit ?? WeatherForecast.UseFahrenheit(unit, RegionInfo.CurrentRegion.IsMetric);
        Chip(WeatherC, !f);
        Chip(WeatherF, f);
        if (w is null)
        {
            WeatherPageTemp.Text = "–";
            WeatherPageGlyph.Text = "";
            WeatherPageDesc.Text = city.Length == 0 ? "Weather is off" : error ?? "Loading…";
            WeatherPageRange.Text = city.Length == 0 ? "City below, then Enter" : "Type a city, then Enter";
            WeatherDays.Children.Clear();
            WeatherFacts.Children.Clear();
            WeatherCurve.Children.Clear();
            WeatherEmpty.Content = city.Length == 0
                ? EmptyState("\uE753", "Weather is off", "Type your city in the box on the left and press Enter. Only the city name is sent, to Open-Meteo.")
                : EmptyState("\uE753", error is null ? "Getting the weather…" : "No weather right now", error ?? "This takes a moment the first time.");
            WeatherEmpty.Visibility = Visibility.Visible;
            return;
        }
        WeatherEmpty.Visibility = Visibility.Collapsed;
        WeatherPageTemp.Text = $"{Math.Round(w.Temperature)}°";
        WeatherPageGlyph.Text = WeatherIcon(w);
        WeatherPageDesc.Text = $"{w.Description} · {w.Place}";
        var d = w.Details;
        WeatherPageRange.Text = d?.Days.Count > 0 ? $"H {Math.Round(d.Days[0].Max)}°  L {Math.Round(d.Days[0].Min)}°" : "";

        WeatherDays.Children.Clear();
        foreach (var day in d?.Days ?? [])
        {
            var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            cell.Children.Add(new TextBlock { Text = day.Date == DateOnly.FromDateTime(DateTime.Now) ? "Today" : day.Date.ToString("ddd", CultureInfo.CurrentCulture), Style = (Style)Resources["Small"], HorizontalAlignment = HorizontalAlignment.Center });
            cell.Children.Add(new TextBlock { Text = WeatherIcon(new WeatherNow(0, f, day.Code, true, "", default)), FontFamily = (FontFamily)Resources["Icons"], FontSize = 15, Foreground = _text, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) });
            cell.Children.Add(new TextBlock { Text = $"{Math.Round(day.Max)}° {Math.Round(day.Min)}°", Style = (Style)Resources["Small"], HorizontalAlignment = HorizontalAlignment.Center });
            WeatherDays.Children.Add(cell);
        }

        WeatherFacts.Children.Clear();
        if (d is not null)
        {
            Fact("Humidity", double.IsNaN(d.Humidity) ? "–" : $"{Math.Round(d.Humidity)}%");
            Fact("Wind", double.IsNaN(d.Wind) ? "–" : $"{Math.Round(d.Wind)} {d.WindUnit}");
            Fact("UV", double.IsNaN(d.UvMax) ? "–" : $"{Math.Round(d.UvMax)} {WeatherForecast.UvBand(d.UvMax)}");
            Fact("Sunrise", d.Sunrise?.ToString("t", CultureInfo.CurrentCulture) ?? "–");
            Fact("Sunset", d.Sunset?.ToString("t", CultureInfo.CurrentCulture) ?? "–");
        }
        DrawWeatherCurve();
    }

    void Fact(string label, string value)
    {
        var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        cell.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), Style = (Style)Resources["Label"], FontSize = 9, HorizontalAlignment = HorizontalAlignment.Center });
        cell.Children.Add(new TextBlock { Text = value, Style = (Style)Resources["Body"], FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        WeatherFacts.Children.Add(cell);
    }

    /// <summary>The next hours as a smooth line with the temperature over every other point.</summary>
    void DrawWeatherCurve()
    {
        WeatherCurve.Children.Clear();
        var hours = _weatherShown?.Details?.Hours;
        double w = WeatherCurve.ActualWidth, h = WeatherCurve.ActualHeight;
        if (hours is not { Count: > 1 } || w < 20 || h < 30)
        {
            return;
        }
        double min = hours.Min(x => x.Temperature), max = hours.Max(x => x.Temperature);
        double span = Math.Max(max - min, 1), top = 16, bottom = h - 16;
        var points = hours.Select((x, i) => new Point(8 + i * (w - 16) / (hours.Count - 1), bottom - (x.Temperature - min) / span * (bottom - top))).ToList();
        var figure = new PathFigure { StartPoint = points[0] };
        for (int i = 1; i < points.Count; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            double mid = (a.X + b.X) / 2;
            figure.Segments.Add(new BezierSegment(new Point(mid, a.Y), new Point(mid, b.Y), b, true));
        }
        WeatherCurve.Children.Add(new Path { Data = new PathGeometry([figure]), Stroke = _text, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
        for (int i = 0; i < hours.Count; i += 2)
        {
            var dot = new Ellipse { Width = 5, Height = 5, Fill = _text };
            Canvas.SetLeft(dot, points[i].X - 2.5);
            Canvas.SetTop(dot, points[i].Y - 2.5);
            WeatherCurve.Children.Add(dot);
            var temp = new TextBlock { Text = $"{Math.Round(hours[i].Temperature)}°", Style = (Style)Resources["Small"], FontSize = 10 };
            Canvas.SetLeft(temp, points[i].X - 8);
            Canvas.SetTop(temp, points[i].Y - 16);
            WeatherCurve.Children.Add(temp);
            var time = new TextBlock { Text = i == 0 ? "Now" : hours[i].Time.ToString("HH", CultureInfo.CurrentCulture), Style = (Style)Resources["Small"], FontSize = 9.5 };
            Canvas.SetLeft(time, points[i].X - 8);
            Canvas.SetTop(time, h - 12);
            WeatherCurve.Children.Add(time);
        }
    }

    void Chip(Button b, bool on)
    {
        b.Background = on ? _text : Brushes.Transparent;
        b.Foreground = on ? _back : _secondary;
    }

    // Units

    UnitCategory _unitCategory = Units.All[0];
    Unit _unitFrom = Units.All[0].Units[2], _unitTo = Units.All[0].Units[7];

    void InitUnits()
    {
        foreach (var c in Units.All)
        {
            var chip = new Button { Style = (Style)Resources["PillButton"], Content = c.Name, Margin = new Thickness(0, 0, 4, 4), Tag = c };
            chip.Click += (_, _) =>
            {
                _unitCategory = c;
                _unitFrom = c.Units[0];
                _unitTo = c.Units[Math.Min(1, c.Units.Count - 1)];
                RenderUnits();
            };
            UnitCategories.Children.Add(chip);
        }
        UnitInput.TextChanged += (_, _) => Convert();
        UnitSwap.Click += (_, _) =>
        {
            (_unitFrom, _unitTo) = (_unitTo, _unitFrom);
            RenderUnits();
        };
        RenderUnits();
    }

    void RenderUnits()
    {
        foreach (Button chip in UnitCategories.Children)
        {
            bool on = ReferenceEquals(chip.Tag, _unitCategory);
            chip.Background = on ? _text : _hover;
            chip.Foreground = on ? _back : _text;
        }
        UnitChips(UnitFrom, _unitFrom, u => _unitFrom = u);
        UnitChips(UnitTo, _unitTo, u => _unitTo = u);
        Convert();
    }

    void UnitChips(Panel panel, Unit current, Action<Unit> chosen)
    {
        panel.Children.Clear();
        foreach (var u in _unitCategory.Units)
        {
            var b = new Button { Style = (Style)Resources["IconButton"], Content = u.Symbol, FontFamily = FontFamily, FontSize = 11, Width = double.NaN, MinWidth = 30, Height = 24, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 2, 2), ToolTip = u.Name };
            AutomationProperties.SetName(b, u.Name);
            Chip(b, u == current);
            b.Click += (_, _) =>
            {
                chosen(u);
                RenderUnits();
            };
            panel.Children.Add(b);
        }
    }

    void Convert()
    {
        UnitInputName.Text = _unitFrom.Name;
        UnitOutputName.Text = _unitTo.Name;
        UnitOutput.Text = double.TryParse(UnitInput.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v)
            || double.TryParse(UnitInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
            ? Units.Format(Units.Convert(v, _unitFrom, _unitTo, _unitCategory.Name)) + " " + _unitTo.Symbol
            : "–";
    }

    // System history: CPU and memory over the last two minutes or so

    readonly Queue<(double Cpu, double Ram)> _spark = new();

    void AddSpark(SystemSample s)
    {
        _spark.Enqueue((s.Cpu ?? 0, s.Memory ?? 0));
        while (_spark.Count > 60)
        {
            _spark.Dequeue();
        }
        if (SystemPage.Visibility == Visibility.Visible)
        {
            DrawSpark();
        }
    }

    void DrawSpark()
    {
        SysSpark.Children.Clear();
        double w = SysSpark.ActualWidth, h = SysSpark.ActualHeight;
        SysSparkLabel.Text = _spark.Count > 1 ? "CPU ━   Memory ┅   last 2 minutes" : "History appears while this page is open";
        if (w < 10 || h < 10)
        {
            return;
        }
        // Quiet guides at 50 % and 100 %.
        foreach (double y in new[] { 1.0, h / 2 })
        {
            SysSpark.Children.Add(new Line { X1 = 0, X2 = w, Y1 = y, Y2 = y, Stroke = _track, StrokeThickness = 1, StrokeDashArray = [1, 3] });
        }
        if (_spark.Count < 2)
        {
            return;
        }
        var samples = _spark.ToArray();
        PointCollection Line(Func<(double Cpu, double Ram), double> pick) =>
            [.. samples.Select((x, i) => new Point(w - (samples.Length - 1 - i) * (w / 59.0), h - 1 - Math.Clamp(pick(x), 0, 100) / 100 * (h - 4)))];
        var cpu = Line(x => x.Cpu);
        var accent = (Resources["AccentBrush"] as SolidColorBrush)?.Color ?? Colors.White;
        // The CPU area, filled with the accent fading down.
        var area = new PointCollection(cpu) { new Point(cpu[^1].X, h), new Point(cpu[0].X, h) };
        SysSpark.Children.Add(new Polygon
        {
            Points = area,
            Fill = new LinearGradientBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B), 90),
        });
        SysSpark.Children.Add(new Polyline { Points = Line(x => x.Ram), Stroke = _secondary, StrokeThickness = 1.2, StrokeDashArray = [2, 2] });
        SysSpark.Children.Add(new Polyline { Points = cpu, Stroke = new SolidColorBrush(accent), StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round });
    }
}
