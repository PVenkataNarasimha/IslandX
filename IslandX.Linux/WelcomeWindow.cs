using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>The welcome tour: three short cards on the first start, and from Settings. Enter goes on, Esc closes it.</summary>
sealed class WelcomeWindow : Window
{
    readonly IReadOnlyList<WelcomeCard> _cards;
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 18) };
    readonly TextBlock _title = new() { FontSize = 24, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.WrapWithOverflow };
    readonly TextBlock _text = new() { FontSize = 14, LineHeight = 21, Opacity = 0.75, TextWrapping = TextWrapping.WrapWithOverflow, Margin = new Thickness(0, 10, 0, 0), MinHeight = 84 };
    readonly Button _skip = new() { Content = "Skip" };
    readonly Button _back = new() { Content = "Back", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _next = new() { MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true, Classes = { "accent" } };
    readonly IBrush _accent;
    int _at;

    /// <summary>Shows the tour, with the island's own shortcut in it when there is one.</summary>
    public static async Task<Window> OpenAsync(IslandSettings settings, Window? owner = null)
    {
        var keys = await DesktopShortcuts.ReadAsync();
        var w = new WelcomeWindow(settings, keys?.GetValueOrDefault("open") ?? "");
        if (owner is not null) w.Show(owner); else w.Show();
        return w;
    }

    WelcomeWindow(IslandSettings settings, string openShortcut)
    {
        _cards = WelcomeTour.Cards(windows: false, openShortcut);
        _accent = new SolidColorBrush(Color.Parse(settings.Theme.AccentColor));
        Title = "Welcome to IslandX";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        RequestedThemeVariant = settings.Theme.IsLight() ? ThemeVariant.Light : ThemeVariant.Dark;

        _skip.Click += (_, _) => Close();
        _back.Click += (_, _) => ShowCard(_at - 1);
        _next.Click += (_, _) =>
        {
            if (_at == _cards.Count - 1) Close(); else ShowCard(_at + 1);
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        DockPanel.SetDock(_skip, Dock.Left);
        DockPanel.SetDock(_next, Dock.Right);
        DockPanel.SetDock(_back, Dock.Right);
        Content = new StackPanel
        {
            Margin = new Thickness(32, 28, 32, 24),
            Children =
            {
                _dots, _title, _text,
                new DockPanel { Margin = new Thickness(0, 26, 0, 0), LastChildFill = false, Children = { _skip, _next, _back } },
            },
        };
        ShowCard(0);
        Opened += (_, _) => _next.Focus();
    }

    void ShowCard(int at)
    {
        _at = Math.Clamp(at, 0, _cards.Count - 1);
        _title.Text = _cards[_at].Title;
        _text.Text = _cards[_at].Text;
        bool last = _at == _cards.Count - 1;
        _next.Content = last ? "Get started" : "Next";
        _back.IsVisible = _at > 0;
        _skip.IsVisible = !last;
        _dots.Children.Clear();
        for (int i = 0; i < _cards.Count; i++)
        {
            bool now = i == _at;
            _dots.Children.Add(new Rectangle { Width = now ? 18 : 6, Height = 6, RadiusX = 3, RadiusY = 3, Fill = now ? _accent : Brushes.Gray });
        }
        AutomationProperties.SetName(_dots, $"Step {_at + 1} of {_cards.Count}");
        _next.Focus();
    }
}
