using Avalonia;
using Avalonia.Controls;

namespace IslandX.Linux;

/// <summary>
/// IslandX's icon in the top bar, with a menu (Ubuntu shows apps' icons there; plain GNOME needs the
/// AppIndicator extension), and hiding the island. A hidden island shows nothing and lets every click
/// through; opening it, from the icon, a shortcut or the app list, shows it again. It also hides while an app
/// from Settings' list is in front (a game, say), until another app comes to the front or it is opened.
/// </summary>
partial class IslandWindow
{
    TrayIcon? _tray;
    NativeMenuItem? _hideItem;

    /// <summary>Hidden now: by the user, or for the app in front.</summary>
    bool _hidden;

    bool _userHidden, _appHides;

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
                    TrayItem("Show your message", FlashMessage),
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

    /// <summary>The user hides or shows the island. Showing it also shows it over an app that hides it.</summary>
    void SetHidden(bool hidden)
    {
        _userHidden = hidden;
        if (!hidden)
        {
            _appHides = false;
        }
        UpdateHidden();
    }

    /// <summary>An app from Settings' list came to the front, or went.</summary>
    void HideForApp(bool hides)
    {
        _appHides = hides;
        UpdateHidden();
    }

    void UpdateHidden()
    {
        bool hidden = _userHidden || _appHides;
        if (_hideItem is not null)
        {
            _hideItem.Header = hidden ? "Show the island" : "Hide the island";
        }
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
        ApplyEdge();
        AnimateBars();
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
