using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IslandX.App.Controls;
using IslandX.Core;

namespace IslandX.App;

/// <summary>Settings > Shortcuts: a key box for every action, and a warning when two share keys.</summary>
public partial class SettingsWindow
{
    void RenderActionShortcuts()
    {
        var keys = _vm.Settings.Shortcuts;
        IslandShortcutRows.Children.Clear();
        ShortcutGroups.Children.Clear();
        foreach (var group in Shortcuts.All.GroupBy(a => a.Group))
        {
            // The island's own actions join the card with the three main shortcuts.
            var rows = IslandShortcutRows;
            if (group.Key != "Island")
            {
                rows = new StackPanel();
                rows.Children.Add(new TextBlock { Text = group.Key, Style = (Style)FindResource("CardTitle") });
                ShortcutGroups.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = rows });
            }
            foreach (var action in group)
            {
                var box = new HotkeyBox
                {
                    Text = keys.GetValueOrDefault(action.Id, ""),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    MinWidth = 220,
                };
                AutomationProperties.SetName(box, "Shortcut: " + action.Name);
                box.TextChanged += (_, _) => _vm.SetActionShortcut(action.Id, box.Text);
                rows.Children.Add(new Row { Label = action.Name, Content = box });
            }
        }
        RenderShortcutConflicts();
    }

    /// <summary>Windows gives a key combination to one action only: say which ones clash.</summary>
    void RenderShortcutConflicts()
    {
        var s = _vm.Settings;
        var assigned = new List<(string Name, string Hotkey)>
        {
            ("Open or close the island", s.ToggleHotkey),
            ("Hide or show the island", s.VisibilityHotkey),
            ("Quick note", s.CaptureHotkey),
        };
        assigned.AddRange(Shortcuts.All.Select(a => (a.Name, s.Shortcuts.GetValueOrDefault(a.Id, ""))));
        var clashes = Shortcuts.Conflicts(assigned);
        ShortcutConflicts.Text = string.Join(Environment.NewLine,
            clashes.Select(c => $"{c.Hotkey} is set for {string.Join(" and ", c.Actions)}. Only \"{c.Actions[0]}\" works: give the other new keys."));
        ShortcutConflictCard.Visibility = clashes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
