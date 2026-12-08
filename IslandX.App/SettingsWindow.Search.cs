using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IslandX.App.Controls;

namespace IslandX.App;

/// <summary>Settings search (Ctrl+K): pages whose words don't match leave the sidebar while you type.</summary>
public partial class SettingsWindow
{
    readonly Dictionary<string, string> _pageWords = [];

    void InitSearch()
    {
        SearchBox.TextChanged += (_, _) => ApplySearch();
        SearchBox.GotKeyboardFocus += (_, _) => SearchHint.Visibility = Visibility.Collapsed;
        SearchBox.LostKeyboardFocus += (_, _) => SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
            else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0)
            {
                e.Handled = true;
                SearchBox.Clear();
            }
        };
    }

    /// <summary>Every label, description, button and check box text on a page, lower case (gathered once).</summary>
    string Words(string page)
    {
        if (!_pageWords.TryGetValue(page, out var words))
        {
            var parts = new List<string>();
            Collect((DependencyObject)FindName(page), parts);
            words = string.Join(" \n", parts).ToLowerInvariant();
            _pageWords[page] = words;
        }
        return words;
    }

    static void Collect(DependencyObject node, List<string> parts)
    {
        switch (node)
        {
            case TextBlock t:
                parts.Add(t.Text);
                break;
            case Row r:
                parts.Add(r.Label ?? "");
                parts.Add(r.Description ?? "");
                break;
            case ContentControl { Content: string s }:
                parts.Add(s);
                break;
        }
        foreach (object child in LogicalTreeHelper.GetChildren(node))
        {
            if (child is DependencyObject d)
            {
                Collect(d, parts);
            }
        }
    }

    void ApplySearch()
    {
        string q = SearchBox.Text.Trim().ToLowerInvariant();
        SearchHint.Visibility = q.Length == 0 && !SearchBox.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
        ListBoxItem? first = null;
        foreach (var item in Nav.Items.OfType<ListBoxItem>())
        {
            if (item.Tag is not string page)
            {
                item.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed; // Group headers only without a search.
                continue;
            }
            string title = (item.Content as Panel)?.Children.OfType<TextBlock>().LastOrDefault()?.Text.ToLowerInvariant() ?? "";
            bool match = q.Length == 0 || title.Contains(q) || q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => Words(page).Contains(w));
            item.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match && first is null)
            {
                first = item;
            }
        }
        if (q.Length > 0 && first is not null && (Nav.SelectedItem as UIElement)?.Visibility != Visibility.Visible)
        {
            Nav.SelectedItem = first; // Shows the best page at once.
        }
    }
}
