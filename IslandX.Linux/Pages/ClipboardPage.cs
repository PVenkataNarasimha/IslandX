using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux.Pages;

/// <summary>The Clipboard page: what was copied, pinned ones first. A click copies it again.</summary>
sealed class ClipboardPage : UserControl
{
    readonly Ui _ui;
    readonly TextBlock _header;
    readonly Button _clear;
    readonly StackPanel _list = new() { Spacing = 4 };
    readonly Control _page, _off;

    public event Action<ClipboardItem>? Copied, PinToggled, Removed;
    public event Action? Cleared;

    public ClipboardPage(Ui ui, Action turnOn)
    {
        _ui = ui;
        _header = ui.Label(12, ui.Secondary);
        _header.Margin = new Thickness(4, 0);
        _clear = ui.TextButton("Clear", () => Cleared?.Invoke(), small: true);
        DockPanel.SetDock(_clear, Dock.Right);
        var top = new DockPanel { Height = 28, Margin = new Thickness(0, 0, 0, 8), Children = { _clear, _header } };
        DockPanel.SetDock(top, Dock.Top);
        var card = ui.Card(new DockPanel { Children = { top, new ScrollViewer { Content = _list } } });
        card.Padding = new Thickness(12);
        _page = card;
        _off = ui.Off($"Clipboard history is off. When it is on, text, pictures and files you copy are kept here, in memory only, until IslandX closes. Only what you pin is saved on this {Os.Computer}. Passwords from password managers are left out.", "Turn on", turnOn);
    }

    public void Show(bool on, ClipboardHistory history)
    {
        Content = on ? _page : _off;
        _list.Children.Clear();
        _clear.IsVisible = history.Items.Any(i => !i.Pinned);
        _header.Text = history.Items.Count == 0 ? "Nothing copied yet." : "Click one to copy it again. Pinned ones stay.";
        foreach (var item in on ? history.Items : [])
        {
            _list.Children.Add(Row(item, history.CanPin));
        }
    }

    DockPanel Row(ClipboardItem item, bool canPin)
    {
        var label = _ui.Label(13, _ui.Text);
        label.Text = item.Label;
        var ago = _ui.Label(11, _ui.Secondary);
        ago.Text = ClipboardHistory.Ago(DateTimeOffset.Now - item.Copied);
        ago.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(ago, Dock.Right);
        Control icon;
        if (item.Picture is { } picture)
        {
            using var data = new MemoryStream(picture.Data);
            icon = new Border { Width = 40, Height = 24, CornerRadius = new CornerRadius(5), Background = new ImageBrush(Bitmap.DecodeToHeight(data, 48)) { Stretch = Stretch.UniformToFill } };
        }
        else
        {
            icon = Ui.Icon(item.Kind == ClipKind.Files ? Icons.File : Icons.Lines, _ui.Secondary, 13);
            icon.Width = 14;
        }
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var copy = _ui.Plain(new DockPanel { Children = { icon, ago, label } }, $"Copy {item.Label}", () => Copied?.Invoke(item));
        copy.Height = 32;
        copy.Padding = new Thickness(10, 0);
        copy.CornerRadius = new CornerRadius(10);
        copy.HorizontalAlignment = HorizontalAlignment.Stretch;
        copy.HorizontalContentAlignment = HorizontalAlignment.Stretch;

        var pin = _ui.IconButton(Icons.Pin, item.Pinned ? "Unpin" : "Pin", () => PinToggled?.Invoke(item), 28);
        _ui.Fill(pin, item.Pinned);
        ((Avalonia.Controls.Shapes.Path)pin.Content!).Fill = item.Pinned ? _ui.Back : _ui.Text;
        pin.IsEnabled = item.Pinned || canPin;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 0, 0, 0), Children = { pin, _ui.IconButton(Icons.Trash, "Remove", () => Removed?.Invoke(item), 28) } };
        DockPanel.SetDock(buttons, Dock.Right);
        return new DockPanel { Children = { buttons, copy } };
    }
}
