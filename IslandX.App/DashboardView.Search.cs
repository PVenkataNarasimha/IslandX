using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// The Search page: a box, and what was found under it. The keyboard stays in the box: the arrows choose,
/// Enter does it. Typing on any other page starts a search too.
/// </summary>
public partial class DashboardView
{
    IReadOnlyList<SearchResult> _found = [];
    int _chosen;

    public event Action<string>? SearchTyped;
    public event Action<SearchResult>? SearchRun;

    /// <summary>Enter, with nothing chosen: the first result.</summary>
    public event Action? SearchEntered;

    void InitSearch()
    {
        SearchBox.MaxLength = Search.MaxLength;
        SearchBox.TextChanged += (_, _) =>
        {
            _chosen = 0;
            SearchHint.Visibility = Vis(SearchBox.Text.Length == 0);
            SearchTyped?.Invoke(SearchBox.Text);
        };
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Up && _found.Count > 0)
            {
                e.Handled = true;
                Choose((_chosen + (e.Key == Key.Down ? 1 : _found.Count - 1)) % _found.Count);
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (_chosen > 0)
                {
                    SearchRun?.Invoke(_found[_chosen]);
                }
                else
                {
                    SearchEntered?.Invoke();
                }
            }
        };
    }

    /// <summary>
    /// A letter or digit typed where nothing else takes it: the search starts with it, or on the Units page the
    /// number. True when it was used.
    /// </summary>
    public bool TypeToSearch(string text)
    {
        if (text.Length == 0 || !char.IsLetterOrDigit(text[0]) || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or ComboBox)
        {
            return false;
        }
        if (Page == DashPage.Units && char.IsDigit(text[0]))
        {
            UnitInput.Text = text; // The number to convert, in place of the one there.
            UnitInput.CaretIndex = text.Length;
            UnitInput.Focus();
            return true;
        }
        if (Page != DashPage.Search)
        {
            ShowPage(DashPage.Search);
        }
        SearchBox.Text += text; // After what is there: just opened, the box doesn't have the keyboard yet.
        SearchBox.CaretIndex = SearchBox.Text.Length;
        SearchBox.Focus();
        return true;
    }

    /// <summary>The page opens empty, with the cursor in the box; closed, it keeps nothing.</summary>
    public void EnterSearch(bool open)
    {
        SearchBox.Text = "";
        if (open)
        {
            Dispatcher.BeginInvoke(() => SearchBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
        else
        {
            SetSearch([]);
        }
    }

    public void SetSearch(IReadOnlyList<SearchResult> found)
    {
        // Apps and files join a moment later: what the arrows chose stays chosen.
        var chosen = _chosen > 0 && _chosen < _found.Count ? _found[_chosen] : null;
        _found = found;
        _chosen = Math.Max(0, chosen is null ? 0 : found.ToList().IndexOf(chosen));
        SearchList.Children.Clear();
        foreach (var result in found)
        {
            SearchList.Children.Add(SearchRow(result));
        }
        Choose(_chosen);
        bool empty = found.Count == 0 && Page == DashPage.Search;
        SearchEmpty.Content = empty ? EmptyState("\uE721", "Type to search", "Apps, files, notes and actions. Or: 15% of 240, 10 km in mi, timer 10, remind 5pm call Ravi, note buy milk") : null;
    }

    Button SearchRow(SearchResult r)
    {
        var icon = new TextBlock { Text = SearchGlyph(r.Kind), FontFamily = (FontFamily)Resources["Icons"], FontSize = 15, Width = 32, VerticalAlignment = VerticalAlignment.Center, Foreground = _accent };
        var title = new TextBlock { Text = r.Title, Style = (Style)Resources["Body"], FontSize = r.Kind == SearchKind.Answer ? 17 : 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var detail = new TextBlock { Text = r.Detail, Style = (Style)Resources["Small"], MaxWidth = 250, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(detail, Dock.Right);
        var row = new Button { Style = (Style)Resources["SearchRow"], Content = new DockPanel { Children = { icon, detail, title } } };
        AutomationProperties.SetName(row, $"{r.Title}, {r.Detail}");
        row.Click += (_, _) => SearchRun?.Invoke(r);
        return row;
    }

    void Choose(int index)
    {
        _chosen = index;
        for (int i = 0; i < SearchList.Children.Count; i++)
        {
            ((Button)SearchList.Children[i]).Background = i == index ? _hover : Brushes.Transparent;
        }
        if (index < SearchList.Children.Count)
        {
            ((Button)SearchList.Children[index]).BringIntoView();
        }
    }

    static string SearchGlyph(SearchKind kind) => kind switch
    {
        SearchKind.App => "\uE71D",
        SearchKind.Answer => "\uE8EF",
        SearchKind.Timer => "\uE916",
        SearchKind.Reminder => "\uE823",
        SearchKind.NewNote or SearchKind.Note => "\uE70B",
        SearchKind.Clip => "\uE77F",
        SearchKind.File => "\uE8A5",
        SearchKind.Web => "\uE774",
        _ => "\uE945",
    };
}
