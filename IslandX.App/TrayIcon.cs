using System.Windows;
using Forms = System.Windows.Forms;

namespace IslandX.App;

/// <summary>Notification-area icon and the menu shared with the island's right-click.</summary>
sealed class TrayIcon : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly Forms.ContextMenuStrip _menu = new();
    readonly IslandWindow _island;
    readonly Forms.ToolStripMenuItem _toggle, _hide;

    public TrayIcon(IslandWindow island, Action openSettings, Action openSettingsFolder, Action exit)
    {
        _island = island;
        _toggle = new Forms.ToolStripMenuItem("Open island", null, (_, _) => _island.ToggleExpanded());
        _hide = new Forms.ToolStripMenuItem("Hide island", null, (_, _) => _island.SetUserHidden(!_island.IsUserHidden));
        _menu.Items.Add(_toggle);
        _menu.Items.Add(_hide);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(new Forms.ToolStripMenuItem("Settings…", null, (_, _) => openSettings()));
        _menu.Items.Add(new Forms.ToolStripMenuItem("Open settings folder", null, (_, _) => openSettingsFolder()));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(new Forms.ToolStripMenuItem("Exit IslandX", null, (_, _) => exit()));
        _menu.Opening += (_, _) =>
        {
            _toggle.Text = _island.IsExpanded ? "Close island" : "Open island";
            _toggle.Enabled = _island.IsVisible;
            _hide.Text = _island.IsUserHidden ? "Show island" : "Hide island";
        };

        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/islandx.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "IslandX",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                if (_island.IsUserHidden) _island.SetUserHidden(false);
                else _island.ToggleExpanded();
            }
        };
        _island.ContextMenuRequested += () => _menu.Show(Forms.Cursor.Position);
    }

    public void ShowMessage(string title, string text, Forms.ToolTipIcon kind = Forms.ToolTipIcon.Info) =>
        _icon.ShowBalloonTip(5000, title, text, kind);

    public void Dispose()
    {
        _icon.Visible = false; // Otherwise a dead icon lingers until the mouse passes over it.
        _icon.Icon?.Dispose();
        _icon.Dispose();
        _menu.Dispose();
    }
}
