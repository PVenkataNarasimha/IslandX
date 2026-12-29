using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>The Weather page: now, the next hours and five days. Without a city it asks for one; that turns weather on.</summary>
sealed class WeatherPage : UserControl
{
    readonly Ui _ui;
    readonly IslandSettings _s;
    readonly TextBox _city;
    readonly TextBlock _message, _temperature, _description, _range;
    readonly ContentControl _icon = new() { HorizontalAlignment = HorizontalAlignment.Left };
    readonly Button _place;
    readonly UniformGrid _hours = new() { Rows = 1 }, _days = new() { Rows = 1 }, _facts = new() { Rows = 1 };
    readonly Border _form;
    readonly Grid _page;

    /// <summary>The user typed this city.</summary>
    public event Action<string>? CityPicked;

    public WeatherPage(Ui ui, IslandSettings s)
    {
        (_ui, _s) = (ui, s);

        _city = ui.Input("City", "Your city", ui.Tile);
        _city.Width = 260;
        _city.MaxLength = 100;
        _city.Text = s.WeatherCity;
        _city.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Pick();
                e.Handled = true;
            }
        };
        _message = ui.Label(12, ui.Secondary);
        _message.TextWrapping = TextWrapping.WrapWithOverflow;
        _message.TextAlignment = TextAlignment.Center;
        _message.MaxWidth = 380;
        var title = ui.Label(20, ui.Text, FontWeight.SemiBold);
        title.Text = "Weather";
        title.HorizontalAlignment = HorizontalAlignment.Center;
        _form = ui.Card(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 14,
            Children =
            {
                title,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = { _city, ui.TextButton("Show", Pick, filled: true) } },
                _message,
            },
        });

        _temperature = ui.Label(40, ui.Text, FontWeight.SemiBold);
        _description = ui.Label(14, ui.Text);
        _range = ui.Label(12, ui.Secondary);
        _place = ui.TextButton("", () => Ask("The weather for another city:"), small: true);
        _place.HorizontalAlignment = HorizontalAlignment.Left;
        _place.Margin = new Thickness(0, 8, 0, 0);
        ToolTip.SetTip(_place, "Change the city");
        var now = ui.Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _icon, _temperature, _description, _range, _place } });
        var ahead = ui.Card(new Grid { RowDefinitions = new("*,*,Auto"), Children = { _hours, _days, _facts } });
        Grid.SetRow(_days, 1);
        Grid.SetRow(_facts, 2);
        Grid.SetColumn(ahead, 2);
        _page = new Grid { ColumnDefinitions = new("170,12,*"), Children = { now, ahead } };
        Content = new Panel { Children = { _form, _page } };
    }

    void Pick()
    {
        string city = (_city.Text ?? "").Trim();
        if (city.Length > 0)
        {
            CityPicked?.Invoke(city);
        }
    }

    void Ask(string message)
    {
        _message.Text = message;
        _form.IsVisible = true;
        _page.IsVisible = false;
        Ui.FocusSoon(_city);
    }

    /// <summary>Ready to type a city, when the page is shown and has none.</summary>
    public void Enter()
    {
        if (_form.IsVisible)
        {
            Ui.FocusSoon(_city);
        }
    }

    public void Show(WeatherNow? w, string? error)
    {
        _form.IsVisible = w is null;
        _page.IsVisible = w is not null;
        if (w is null)
        {
            _message.Text = !_s.WeatherEnabled || _s.WeatherCity.Length == 0
                ? "Type your city to see the weather. Only the city's name and place are sent, to Open-Meteo, a free weather service." : error ?? "Getting the weather…";
            return;
        }
        _icon.Content = Ui.Icon(Icon(w.Kind, w.IsDay), _ui.Text, 40);
        _temperature.Text = $"{Math.Round(w.Temperature)}°";
        _description.Text = w.Description;
        ((TextBlock)_place.Content!).Text = w.Place;
        var d = w.Details;
        _range.Text = d?.Days.Count > 0 ? $"High {Math.Round(d.Days[0].Max)}°, low {Math.Round(d.Days[0].Min)}°" : "";

        _hours.Children.Clear();
        _days.Children.Clear();
        _facts.Children.Clear();
        if (d is null)
        {
            return;
        }
        foreach (var h in d.Hours.Where((_, i) => i % 2 == 0))
        {
            bool isDay = d.Sunrise is not { } rise || d.Sunset is not { } set || (h.Time.TimeOfDay >= rise.TimeOfDay && h.Time.TimeOfDay < set.TimeOfDay);
            _hours.Children.Add(Cell(Clock.Time(h.Time, _s.ClockFormat, CultureInfo.CurrentCulture), WeatherCodes.Kind(h.Code), isDay, $"{Math.Round(h.Temperature)}°"));
        }
        foreach (var day in d.Days)
        {
            string name = day.Date == DateOnly.FromDateTime(DateTime.Now) ? "Today" : day.Date.ToString("ddd", CultureInfo.CurrentCulture);
            _days.Children.Add(Cell(name, WeatherCodes.Kind(day.Code), true, $"{Math.Round(day.Max)}° {Math.Round(day.Min)}°"));
        }
        Fact("Humidity", double.IsNaN(d.Humidity) ? "–" : $"{Math.Round(d.Humidity)}%");
        Fact("Wind", double.IsNaN(d.Wind) ? "–" : $"{Math.Round(d.Wind)} {d.WindUnit}");
        Fact("UV", double.IsNaN(d.UvMax) ? "–" : $"{Math.Round(d.UvMax)} {WeatherForecast.UvBand(d.UvMax)}");
        Fact("Sunrise", d.Sunrise is { } up ? Clock.Time(up, _s.ClockFormat, CultureInfo.CurrentCulture) : "–");
        Fact("Sunset", d.Sunset is { } down ? Clock.Time(down, _s.ClockFormat, CultureInfo.CurrentCulture) : "–");
    }

    StackPanel Cell(string name, WeatherKind kind, bool isDay, string value) => new()
    {
        Spacing = 4,
        VerticalAlignment = VerticalAlignment.Center,
        Children = { Centered(11, _ui.Secondary, name), Ui.Icon(Icon(kind, isDay), _ui.Text, 18), Centered(12, _ui.Text, value) },
    };

    void Fact(string name, string value) => _facts.Children.Add(new StackPanel { Children = { Centered(10, _ui.Secondary, name), Centered(12, _ui.Text, value) } });

    TextBlock Centered(double size, IBrush brush, string text)
    {
        var label = _ui.Label(size, brush);
        label.Text = text;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    public static string Icon(WeatherKind kind, bool isDay) => kind switch
    {
        WeatherKind.Clear => isDay ? Icons.Sun : Icons.Moon,
        WeatherKind.PartlyCloudy => isDay ? Icons.SunCloud : Icons.Cloud,
        WeatherKind.Fog => Icons.Fog,
        WeatherKind.Rain => Icons.Rain,
        WeatherKind.Snow => Icons.Snow,
        WeatherKind.Storm => Icons.Storm,
        _ => Icons.Cloud,
    };
}
