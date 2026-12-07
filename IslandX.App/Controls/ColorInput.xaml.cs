using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IslandX.Core;
using Forms = System.Windows.Forms;

namespace IslandX.App.Controls;

/// <summary>A color as #AARRGGBB text, with a swatch that opens the Windows color picker.</summary>
public partial class ColorInput : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(ColorInput),
        new FrameworkPropertyMetadata("#FF000000", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((ColorInput)d).ShowValue()));

    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public ColorInput()
    {
        InitializeComponent();
        Swatch.Click += (_, _) => Pick();
        // Only complete, valid colors are passed on, so the island never flashes while typing.
        Hex.TextChanged += (_, _) =>
        {
            string text = Hex.Text.Trim();
            if (Values.IsValid(text) && !string.Equals(text, Value, StringComparison.OrdinalIgnoreCase))
            {
                Value = text.ToUpperInvariant();
            }
        };
        Hex.LostKeyboardFocus += (_, _) => ShowValue(); // Drops an unfinished edit.
        Loaded += (_, _) => ShowValue();
    }

    void ShowValue()
    {
        if (!string.Equals(Hex.Text.Trim(), Value, StringComparison.OrdinalIgnoreCase))
        {
            Hex.Text = Value;
        }
        if (Values.IsValid(Value))
        {
            var brush = new SolidColorBrush(IslandView.ParseColor(Value));
            brush.Freeze();
            Fill.Fill = brush;
        }
    }

    void Pick()
    {
        Color current = Values.IsValid(Value) ? IslandView.ParseColor(Value) : System.Windows.Media.Colors.Black;
        using var dialog = new Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B),
        };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            var c = dialog.Color;
            // The Windows picker has no transparency: keep the current alpha.
            Value = $"#{current.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        }
    }
}
