using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The welcome tour, in the theme's colours: shown on the first start and from Settings > About.</summary>
public partial class WelcomeWindow : Window
{
    readonly IReadOnlyList<WelcomeCard> _cards;
    int _at;

    public WelcomeWindow(IslandSettings settings)
    {
        bool light = settings.Theme.IsLight();
#pragma warning disable WPF0001 // ThemeMode is marked experimental; it styles the Fluent controls.
        ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        InitializeComponent();
        DesignSystem.ApplyTheme(Resources, settings.Theme);
        SourceInitialized += (_, _) =>
        {
            DesignSystem.ApplyBackdrop(this);
            DesignSystem.ApplyTitleBar(this, light);
        };
        _cards = WelcomeTour.Cards(windows: true, settings.ToggleHotkey);
        SkipButton.Click += (_, _) => Close();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) Close();
        };
        BackButton.Click += (_, _) => Show(_at - 1);
        NextButton.Click += (_, _) =>
        {
            if (_at == _cards.Count - 1) Close(); else Show(_at + 1);
        };
        Show(0);
    }

    void Show(int at)
    {
        _at = Math.Clamp(at, 0, _cards.Count - 1);
        CardTitle.Text = _cards[_at].Title;
        CardText.Text = _cards[_at].Text;
        bool last = _at == _cards.Count - 1;
        NextButton.Content = last ? "Get started" : "Next";
        BackButton.Visibility = _at > 0 ? Visibility.Visible : Visibility.Hidden;
        SkipButton.Visibility = last ? Visibility.Hidden : Visibility.Visible;
        Dots.Children.Clear();
        for (int i = 0; i < _cards.Count; i++)
        {
            var dot = new Rectangle { Width = i == _at ? 18 : 6, Height = 6, RadiusX = 3, RadiusY = 3, Margin = new Thickness(0, 0, 6, 0) };
            dot.SetResourceReference(Shape.FillProperty, i == _at ? "Ix.Accent" : "Ix.TextTertiary");
            Dots.Children.Add(dot);
        }
        AutomationProperties.SetName(Dots, $"Step {_at + 1} of {_cards.Count}");
        NextButton.Focus();
    }
}
