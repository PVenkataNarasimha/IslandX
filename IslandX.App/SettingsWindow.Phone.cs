using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IslandX.Services;

namespace IslandX.App;

/// <summary>The Phone page: the link with IslandX on a phone, the paired phones, and the PC's address to type by hand.</summary>
public partial class SettingsWindow
{
    void InitPhone(IslandWindow island)
    {
        PairPhoneButton.Click += (_, _) => island.StartPairing();
        SendFilesButton.Click += (_, _) =>
        {
            var pick = new Microsoft.Win32.OpenFileDialog { Title = "Send to your phone", Multiselect = true };
            if (pick.ShowDialog(this) == true)
            {
                island.SendFilesToPhone(pick.FileNames);
            }
        };
        PhoneFirewallNote.Visibility = AppPackage.IsPackaged ? Visibility.Collapsed : Visibility.Visible;
        void Render() => RenderPhones(island);
        island.PhonesChanged += Render;
        Closed += (_, _) => island.PhonesChanged -= Render;
        PagePhone.IsVisibleChanged += (_, _) => Render();
    }

    /// <summary>The paired phones, each with Forget; and where a phone can find this PC by hand.</summary>
    void RenderPhones(IslandWindow island)
    {
        if (!PagePhone.IsVisible)
        {
            return; // Reads phones.json and the networks: only for who looks.
        }
        PhoneProblemText.Text = island.PhoneLinkProblem;
        PhoneProblemText.Visibility = island.PhoneLinkProblem is null ? Visibility.Collapsed : Visibility.Visible;
        PhoneList.Children.Clear();
        foreach (var phone in island.PairedPhones)
        {
            var forget = new Button { Content = "Forget" };
            AutomationProperties.SetName(forget, $"Forget {phone.Name}");
            forget.Click += (_, _) => island.ForgetPhone(phone.Id);
            DockPanel.SetDock(forget, Dock.Right);
            var name = new TextBlock { Text = $"Paired: {phone.Name}", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            PhoneList.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { forget, name } });
        }
        var addresses = island.PhoneAddresses();
        PhoneAddressText.Text = $"If the phone doesn't find this PC by itself, type this on the phone: {string.Join(" or ", addresses)}";
        PhoneAddressText.Visibility = addresses.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
