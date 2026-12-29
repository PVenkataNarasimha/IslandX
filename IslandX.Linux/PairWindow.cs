using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using IslandX.Core;

namespace IslandX.Linux;

/// <summary>
/// A phone asks to pair: the code it should show too, and whether to pair. Codes that differ mean something in
/// between, so then the answer is no.
/// </summary>
sealed class PairWindow : Window
{
    /// <summary>What it asks about.</summary>
    public PairRequest Request { get; }

    public PairWindow(PairRequest request, bool light)
    {
        Request = request;
        Title = "Pair a phone";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;

        var code = new TextBlock
        {
            Text = $"{request.Code[..3]} {request.Code[3..]}",
            FontSize = 40,
            FontWeight = FontWeight.SemiBold,
            LetterSpacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        // Not the default button: the window comes to the front by itself, and an Enter meant for the app the user was
        // in must not be the answer.
        var pair = new Button { Content = "Pair", Classes = { "accent" } };
        var no = new Button { Content = "Don't pair", IsCancel = true };
        pair.Click += (_, _) => Answer(true);
        no.Click += (_, _) => Answer(false);
        Closed += (_, _) => request.Answer(false); // Closed without an answer: no. After one, it changes nothing.
        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = $"Pair with {request.PhoneName}?", FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.WrapWithOverflow },
                new TextBlock { Text = "The phone shows a code too. Pair only if it is this one:", TextWrapping = TextWrapping.WrapWithOverflow },
                code,
                new TextBlock
                {
                    Text = "A different code means another device may be listening in: then don't pair.",
                    FontSize = 12,
                    Opacity = 0.6,
                    TextWrapping = TextWrapping.WrapWithOverflow,
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, pair } },
            },
        };
    }

    void Answer(bool yes)
    {
        Request.Answer(yes);
        Close();
    }
}
