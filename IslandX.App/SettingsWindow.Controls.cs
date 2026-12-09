using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IslandX.Core;

namespace IslandX.App;

/// <summary>Settings > Features > Controls shortcuts: which Windows shortcuts the Controls page shows, and their order.</summary>
public partial class SettingsWindow
{
    void RenderShortcutList()
    {
        var chosen = ControlShortcuts.Clean(_vm.Settings.ControlShortcutIds);
        ShortcutList.Children.Clear();
        // Shown ones first, in their order; then the rest.
        var rows = chosen.Concat(ControlShortcuts.All.Select(s => s.Id).Except(chosen));
        foreach (string id in rows)
        {
            var s = ControlShortcuts.Find(id)!;
            int at = chosen.IndexOf(id);
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var down = MoveButton("", $"Move {s.Name} down", at >= 0 && at < chosen.Count - 1, () => Swap(chosen, at, at + 1));
            var up = MoveButton("", $"Move {s.Name} up", at > 0, () => Swap(chosen, at, at - 1));
            DockPanel.SetDock(down, Dock.Right);
            DockPanel.SetDock(up, Dock.Right);
            var check = new CheckBox { Content = s.Name, IsChecked = at >= 0, VerticalAlignment = VerticalAlignment.Center };
            check.Click += (_, _) =>
            {
                if (check.IsChecked == true)
                {
                    chosen.Add(id);
                }
                else
                {
                    chosen.Remove(id);
                }
                SaveShortcuts(chosen);
            };
            row.Children.Add(down);
            row.Children.Add(up);
            row.Children.Add(check);
            ShortcutList.Children.Add(row);
        }

        void Swap(List<string> list, int a, int b)
        {
            (list[a], list[b]) = (list[b], list[a]);
            SaveShortcuts(list);
        }
    }

    Button MoveButton(string glyph, string name, bool enabled, Action move)
    {
        var b = new Button
        {
            Content = glyph,
            FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Width = 30,
            Height = 26,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            IsEnabled = enabled,
            Visibility = enabled ? Visibility.Visible : Visibility.Hidden,
        };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => move();
        return b;
    }

    void SaveShortcuts(List<string> ids)
    {
        _vm.SetShortcuts(ids);
        RenderShortcutList();
    }
}
