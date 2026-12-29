using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>The Notifications page: what other apps said since IslandX started, by app.</summary>
sealed class NotificationsPage : UserControl
{
    readonly Ui _ui;
    readonly TextBlock _header;
    readonly Button _quiet, _clear;
    readonly StackPanel _list = new() { Spacing = 4 };
    readonly Control _page, _off;

    public event Action? Cleared, QuietToggled;
    public event Action<string>? AppMuted;

    public NotificationsPage(Ui ui, Action turnOn)
    {
        _ui = ui;
        _header = ui.Label(12, ui.Secondary);
        _header.Margin = new Thickness(4, 0);
        _quiet = ui.TextButton("Quiet", () => QuietToggled?.Invoke(), small: true);
        _clear = ui.TextButton("Clear", () => Cleared?.Invoke(), small: true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _quiet, _clear } };
        DockPanel.SetDock(buttons, Dock.Right);
        var top = new DockPanel { Height = 28, Margin = new Thickness(0, 0, 0, 8), Children = { buttons, _header } };
        DockPanel.SetDock(top, Dock.Top);
        var card = ui.Card(new DockPanel { Children = { top, new ScrollViewer { Content = _list } } });
        card.Padding = new Thickness(12);
        _page = card;
        _off = ui.Off("Notifications are off. When they are on, other apps' notifications are kept here, in memory only, until IslandX closes. Settings has a switch to show them on the island too.", "Turn on", turnOn);
    }

    /// <param name="problem">Why none arrive, or null.</param>
    public void Show(bool on, NotificationHistory history, bool onIsland, bool quiet, string? problem)
    {
        Content = on ? _page : _off;
        _list.Children.Clear();
        _quiet.IsVisible = onIsland;
        _ui.Mark(_quiet, quiet);
        _clear.IsVisible = history.Items.Count > 0;
        _header.Text = problem ?? (history.Items.Count == 0 ? "No notifications since IslandX started."
            : onIsland && quiet ? "Quiet: kept here without showing on the island." : "Since IslandX started. Kept in memory only.");
        foreach (var group in on ? history.Groups() : [])
        {
            _list.Children.Add(Header(group.Key, group.Count()));
            foreach (var n in group.Take(5))
            {
                _list.Children.Add(Row(n));
            }
        }
    }

    DockPanel Header(string app, int count)
    {
        var name = _ui.Label(12, _ui.Secondary, FontWeight.SemiBold);
        name.Text = (app.Length > 0 ? app : "Unknown app") + (count > 1 ? $" · {count}" : "");
        var row = new DockPanel { Margin = new Thickness(4, 4, 0, 0) };
        if (app.Length > 0)
        {
            var mute = _ui.TextButton("Ignore app", () => AppMuted?.Invoke(app), small: true);
            mute.Height = 24;
            ToolTip.SetTip(mute, "Undo it in Settings");
            DockPanel.SetDock(mute, Dock.Right);
            row.Children.Add(mute);
        }
        row.Children.Add(name);
        return row;
    }

    Border Row(NotificationRecord n)
    {
        var when = _ui.Label(11, _ui.Secondary);
        when.Text = ClipboardHistory.Ago(DateTimeOffset.Now - n.Time);
        when.Margin = new Thickness(8, 0, 0, 0);
        when.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(when, Dock.Right);
        var title = _ui.Label(13, _ui.Text, FontWeight.Medium);
        title.Text = ClipboardHistory.Preview(n.Title, 200);
        var text = new StackPanel { Children = { title } };
        if (n.Body.Length > 0)
        {
            var body = _ui.Label(12, _ui.Secondary);
            body.Text = ClipboardHistory.Preview(n.Body, 300);
            body.TextWrapping = TextWrapping.WrapWithOverflow;
            body.MaxLines = 2;
            text.Children.Add(body);
        }
        return new Border { Background = _ui.Tile, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6), Child = new DockPanel { Children = { when, text } } };
    }
}
