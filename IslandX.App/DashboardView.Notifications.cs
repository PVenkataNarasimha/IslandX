using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The Notifications page: the memory-only history, grouped by app.</summary>
public partial class DashboardView
{
    public event Action? NotificationsTurnOn, NotificationsClear, NotificationsQuietToggle;
    public event Action<string>? NotificationMuteApp;

    // App icons, decoded once per byte array (the watcher keeps one array per app).
    readonly Dictionary<byte[], ImageSource?> _notifIcons = new(ReferenceEqualityComparer.Instance);

    void InitNotifications()
    {
        NotifOnButton.Click += (_, _) => NotificationsTurnOn?.Invoke();
        NotifClearButton.Click += (_, _) => NotificationsClear?.Invoke();
        NotifQuietButton.Click += (_, _) => NotificationsQuietToggle?.Invoke();
    }

    /// <param name="quietNow">Quiet for any reason; <paramref name="quietOwn"/> is IslandX's switch, <paramref name="quietFocus"/> Windows' Focus.</param>
    public void SetNotifications(NotificationHistory history, bool enabled, string? problem, bool quietNow, bool quietOwn, bool quietFocus, bool keepHistory, DateTimeOffset now)
    {
        NotifList.Children.Clear();
        string? message = !enabled ? "Notifications are off. When on, other apps' notifications show on the island and are kept here, in memory only, until IslandX closes."
            : problem is not null ? problem
            : !keepHistory ? "Notification history is off (Settings > Notifications)."
            : history.Items.Count == 0 ? "No notifications since IslandX started."
            : null;
        NotifOff.Visibility = Vis(message is not null);
        NotifMessage.Text = message ?? "";
        NotifOnButton.Visibility = Vis(!enabled);
        NotifClearButton.Visibility = Vis(enabled && history.Items.Count > 0);
        NotifQuietButton.Visibility = Vis(enabled);
        NotifQuietButton.Content = quietOwn ? "Quiet: on" : "Quiet: off";
        NotifHeader.Text = !enabled ? "NOTIFICATIONS"
            : quietFocus && !quietOwn ? "QUIET WHILE WINDOWS FOCUS IS ON"
            : quietNow ? "QUIET · KEPT HERE WITHOUT POPPING UP"
            : $"{history.Items.Count} SINCE ISLANDX STARTED";
        if (message is not null)
        {
            return;
        }
        foreach (var group in history.Groups())
        {
            NotifList.Children.Add(GroupHeader(group.Key, group.First().Icon, group.Count()));
            foreach (var n in group.Take(5))
            {
                var item = new DockPanel { Margin = new Thickness(26, 1, 0, 5) };
                var when = new TextBlock { Text = Ago(now - n.Time), Style = (Style)Resources["Small"], Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                DockPanel.SetDock(when, Dock.Right);
                item.Children.Add(when);
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = n.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = _text, TextTrimming = TextTrimming.CharacterEllipsis });
                if (n.Body.Length > 0)
                {
                    text.Children.Add(new TextBlock { Text = n.Body, Style = (Style)Resources["Small"], TextWrapping = TextWrapping.Wrap, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis });
                }
                item.Children.Add(text);
                NotifList.Children.Add(item);
            }
        }
    }

    FrameworkElement GroupHeader(string app, byte[]? iconBytes, int count)
    {
        var row = new DockPanel { Margin = new Thickness(0, NotifList.Children.Count == 0 ? 0 : 6, 0, 3) };
        if (app.Length > 0)
        {
            var mute = new Button { Style = (Style)Resources["PillButton"], Height = 22, Content = "Mute", Padding = new Thickness(10, 0, 10, 0), ToolTip = $"Ignore {app}'s notifications. Undo in Settings > Notifications." };
            System.Windows.Automation.AutomationProperties.SetName(mute, $"Mute {app}");
            mute.Click += (_, _) => NotificationMuteApp?.Invoke(app);
            DockPanel.SetDock(mute, Dock.Right);
            row.Children.Add(mute);
        }
        FrameworkElement icon = NotificationIcon(iconBytes) is { } source
            ? new Image { Source = source, Width = 18, Height = 18 }
            : new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Foreground = _secondary, Width = 18, TextAlignment = TextAlignment.Center };
        icon.Margin = new Thickness(0, 0, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock
        {
            Text = (app.Length > 0 ? app : "Unknown app") + (count > 1 ? $"  ·  {count}" : ""),
            Style = (Style)Resources["Label"], VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }

    ImageSource? NotificationIcon(byte[]? bytes)
    {
        if (bytes is null)
        {
            return null;
        }
        if (!_notifIcons.TryGetValue(bytes, out var image))
        {
            _notifIcons[bytes] = image = IslandWindow.DecodeArt(bytes);
        }
        return image;
    }
}
