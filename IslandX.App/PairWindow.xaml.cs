using System.Windows;
using System.Windows.Automation;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// A phone asks to pair: the code it should show too, and whether to pair. Codes that differ mean something in
/// between, so then the answer is no.
/// </summary>
public partial class PairWindow : Window
{
    public PairRequest Request { get; }

    public PairWindow(PairRequest request, IslandTheme theme)
    {
        Request = request;
        bool light = theme.IsLight();
#pragma warning disable WPF0001 // ThemeMode is marked experimental; it styles the Fluent controls.
        ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        InitializeComponent();
        DesignSystem.ApplyTheme(Resources, theme);
        SourceInitialized += (_, _) =>
        {
            DesignSystem.ApplyBackdrop(this);
            DesignSystem.ApplyTitleBar(this, light);
        };
        Question.Text = $"Pair with {request.PhoneName}?";
        Code.Text = $"{request.Code[..3]} {request.Code[3..]}";
        AutomationProperties.SetName(Code, string.Join(' ', request.Code.ToCharArray())); // Read out digit by digit.
        PairButton.Click += (_, _) =>
        {
            request.Answer(true);
            Close();
        };
        NoButton.Click += (_, _) => Close();
        Closed += (_, _) => request.Answer(false); // Closed without a yes: no. After one, it changes nothing.
    }
}
