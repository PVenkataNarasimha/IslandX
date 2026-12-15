using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>The Units page: type a number, and every unit of its kind shows it. A click on a unit counts the number in that one.</summary>
sealed class UnitsPage : UserControl
{
    readonly Ui _ui;
    readonly TextBox _value;
    readonly TextBlock _from;
    readonly UniformGrid _results = new() { Columns = 3, Rows = 3, Margin = new Thickness(-3, 0) };
    readonly Dictionary<UnitCategory, Button> _kinds = [];
    UnitCategory _kind = Units.All[0];
    Unit _unit = Units.All[0].Units[0];

    public UnitsPage(Ui ui)
    {
        _ui = ui;
        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var kind in Units.All)
        {
            kinds.Children.Add(_kinds[kind] = ui.TextButton(kind.Name, () => Pick(kind, kind.Units.FirstOrDefault(u => u.ToBase == 1) ?? kind.Units[0]), small: true));
        }
        _value = ui.Input("Number to convert", "Number", ui.Tile);
        _value.Width = 170;
        _value.MaxLength = 30;
        _value.Text = "1";
        _value.TextChanged += (_, _) => Convert();
        _from = ui.Label(14, ui.Text, FontWeight.Medium);
        var input = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 10), Children = { _value, _from } };
        DockPanel.SetDock(kinds, Dock.Top);
        DockPanel.SetDock(input, Dock.Top);
        var card = ui.Card(new DockPanel { Children = { kinds, input, _results } });
        card.Padding = new Thickness(14);
        Content = card;
        Pick(_kind, _kind.Units[2]);
    }

    /// <summary>Ready to type, when the page is shown.</summary>
    public void Enter()
    {
        _value.SelectAll();
        Ui.FocusSoon(_value);
    }

    void Pick(UnitCategory kind, Unit unit)
    {
        (_kind, _unit) = (kind, unit);
        foreach (var (k, b) in _kinds)
        {
            _ui.Mark(b, k == kind);
        }
        _from.Text = unit.Name;
        Convert();
    }

    void Convert()
    {
        double? value = double.TryParse(_value.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v)
            || double.TryParse(_value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : null;
        _results.Children.Clear();
        foreach (var unit in _kind.Units)
        {
            string number = value is { } n ? Units.Format(Units.Convert(n, _unit, unit, _kind.Name)) : "–";
            var amount = _ui.Label(15, _ui.Text, FontWeight.SemiBold);
            amount.Text = $"{number} {unit.Symbol}";
            var name = _ui.Label(10, _ui.Secondary);
            name.Text = unit.Name;
            var tile = _ui.TextButton("", () => Pick(_kind, unit));
            tile.Content = new StackPanel { Children = { amount, name } };
            tile.Height = 42;
            tile.Margin = new Thickness(3);
            tile.Padding = new Thickness(12, 0);
            tile.CornerRadius = new CornerRadius(12);
            tile.HorizontalAlignment = HorizontalAlignment.Stretch;
            tile.HorizontalContentAlignment = HorizontalAlignment.Left;
            if (unit == _unit)
            {
                tile.Background = _ui.Hover;
            }
            AutomationProperties.SetName(tile, $"{number} {unit.Name}");
            _results.Children.Add(tile);
        }
    }
}
