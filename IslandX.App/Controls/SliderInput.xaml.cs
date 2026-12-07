using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace IslandX.App.Controls;

/// <summary>A slider with a box for typing an exact value. Values the user enters are kept within range.</summary>
public partial class SliderInput : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(SliderInput),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((SliderInput)d).Sync()));

    bool _syncing;

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public double Minimum { get; set; }
    public double Maximum { get; set; } = 100;
    public double Step { get; set; } = 1;

    /// <summary>Shown after the number, e.g. "px", "ms", "%".</summary>
    public string Unit { get; set; } = "";

    public SliderInput()
    {
        InitializeComponent();
        Slider.ValueChanged += (_, e) =>
        {
            if (!_syncing && IsLoaded)
            {
                Value = e.NewValue; // Only user drags get here.
            }
        };
        Box.LostKeyboardFocus += (_, _) => CommitText();
        Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitText();
            }
        };
        Loaded += (_, _) =>
        {
            string? name = AutomationProperties.GetName(this);
            AutomationProperties.SetName(Slider, name);
            AutomationProperties.SetName(Box, name);
            Sync();
        };
    }

    /// <summary>Shows Value in the slider and the box without writing anything back.</summary>
    void Sync()
    {
        _syncing = true;
        try
        {
            Slider.Minimum = Minimum;
            Slider.Maximum = Maximum;
            Slider.TickFrequency = Slider.SmallChange = Slider.LargeChange = Step;
            Slider.Value = Value;
            string number = Value.ToString(Step < 1 ? "0.##" : "0", CultureInfo.CurrentCulture);
            Box.Text = Unit.Length > 0 ? $"{number} {Unit}" : number;
        }
        finally
        {
            _syncing = false;
        }
    }

    void CommitText()
    {
        string text = Unit.Length > 0 ? Box.Text.Replace(Unit, "", StringComparison.OrdinalIgnoreCase) : Box.Text;
        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out double v) && double.IsFinite(v))
        {
            double snapped = Math.Clamp(Math.Round(v / Step) * Step, Minimum, Maximum);
            if (snapped != Value)
            {
                Value = snapped;
                return; // Value's change callback updates the box.
            }
        }
        Sync(); // Restores the text after invalid input.
    }
}
