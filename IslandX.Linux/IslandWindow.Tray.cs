using Avalonia;
using Avalonia.Controls;

namespace IslandX.Linux;

/// <summary>
/// IslandX's icon in the top bar, with a menu (Ubuntu shows apps' icons there; plain GNOME needs the
/// AppIndicator extension), and hiding the island. A hidden island shows nothing and lets every click
/// through; opening it, from the icon, a shortcut or the app list, shows it again.
/// </summary>
partial class IslandWindow
{
    TrayIcon? _tray;
    NativeMenuItem? _hideItem;
    bool _hidden;

    void StartTray()
    {
        using var png = typeof(IslandWindow).Assembly.GetManifestResourceStream("islandx.png");
        if (png is null)
        {
            return;
        }
        _hideItem = TrayItem("Hide the island", () => SetHidden(!_hidden));
        _tray = new TrayIcon
        {
            Icon = new WindowIcon(png),
            ToolTipText = "IslandX",
            Menu = new NativeMenu
            {
                Items =
                {
                    TrayItem("Open the island", OpenDashboard),
                    _hideItem,
                    TrayItem("Settings", OpenSettings),
                    new NativeMenuItemSeparator(),
                    TrayItem("Quit IslandX", Close),
                },
            },
        };
        _tray.Clicked += (_, _) => OpenDashboard();
        TrayIcon.SetIcons(Application.Current!, [_tray]);
    }

    void StopTray() => _tray?.Dispose();

    void SetHidden(bool hidden)
    {
        if (hidden == _hidden)
        {
            return;
        }
        if (hidden)
        {
            Show(Face.Compact);
        }
        _hidden = hidden;
        _pill.IsVisible = !hidden;
        if (_hideItem is not null)
        {
            _hideItem.Header = hidden ? "Show the island" : "Hide the island";
        }
        ApplyEdge();
        TakeMouse();
        if (!hidden)
        {
            ShowReminderIfDue(); // One may have waited.
        }
    }

    static NativeMenuItem TrayItem(string text, Action click)
    {
        var item = new NativeMenuItem(text);
        item.Click += (_, _) => click();
        return item;
    }
}
