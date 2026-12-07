using System.Windows.Controls;
using System.Windows.Data;

namespace IslandX.App.Controls;

/// <summary>
/// XAML shorthand for a two-way binding to a setting:
/// <c>{c:Setting Theme.CompactWidth}</c> binds to SettingsViewModel.Settings.Theme.CompactWidth,
/// pushes every change immediately, and raises Binding.SourceUpdated so the
/// settings window can apply and save it.
/// </summary>
public sealed class Setting : Binding
{
    public Setting(string path) : base("Settings." + path)
    {
        Mode = BindingMode.TwoWay;
        UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged;
        NotifyOnSourceUpdated = true;
    }
}

/// <summary>A settings row: label (and optional description) on the left, the control on the right.</summary>
public sealed class Row : ContentControl
{
    public static readonly System.Windows.DependencyProperty LabelProperty =
        System.Windows.DependencyProperty.Register(nameof(Label), typeof(string), typeof(Row));

    public static readonly System.Windows.DependencyProperty DescriptionProperty =
        System.Windows.DependencyProperty.Register(nameof(Description), typeof(string), typeof(Row));

    public string? Label
    {
        get => (string?)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? Description
    {
        get => (string?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }
}
