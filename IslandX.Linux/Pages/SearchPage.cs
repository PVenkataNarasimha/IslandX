using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using IslandX.Core;

namespace IslandX.Linux.Pages;

/// <summary>
/// The Search page: a box, and what was found under it. The keyboard stays in the box: the arrows choose,
/// Enter does it.
/// </summary>
sealed class SearchPage : UserControl
{
    readonly Ui _ui;
    readonly TextBox _box;
    readonly StackPanel _list = new();
    readonly TextBlock _hint;
    IReadOnlyList<SearchResult> _found = [];
    int _chosen;

    public event Action<string>? Typed;
    public event Action<SearchResult>? Chosen;

    /// <summary>Enter, with nothing chosen: the first result.</summary>
    public event Action? Entered;

    public SearchPage(Ui ui)
    {
        _ui = ui;
        _box = ui.Input("Search", "Search, or ask for a sum, a timer, a reminder", ui.Tile);
        _box.FontSize = 16;
        _box.Height = 38;
        _box.MaxLength = Search.MaxLength;
        _box.Margin = new Thickness(0, 0, 0, 8);
        _box.TextChanged += (_, _) =>
        {
            _chosen = 0;
            Typed?.Invoke(Text);
        };
        _box.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _hint = ui.Label(13, ui.Secondary);
        _hint.Text = "Apps, files, notes and actions.\nOr: 15% of 240 · 10 km in mi · timer 10 · remind 5pm call Ravi · note buy milk";
        _hint.TextAlignment = TextAlignment.Center;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(_box, Dock.Top);
        var card = ui.Card(new DockPanel { Children = { _box, new Panel { Children = { new ScrollViewer { Content = _list }, _hint } } } });
        card.Padding = new Thickness(12);
        Content = card;
    }

    public string Text => _box.Text ?? "";

    /// <summary>Empty again, or with the first letters typed elsewhere, and ready to type.</summary>
    public void Enter(string text = "")
    {
        _box.Text = text;
        _box.CaretIndex = text.Length;
        Ui.FocusSoon(_box);
    }

    public void Show(IReadOnlyList<SearchResult> found)
    {
        // Apps and files join a moment later: what the arrows chose stays chosen.
        var chosen = _chosen > 0 && _chosen < _found.Count ? _found[_chosen] : null;
        _found = found;
        _chosen = Math.Max(0, chosen is null ? 0 : found.ToList().IndexOf(chosen));
        _hint.IsVisible = found.Count == 0;
        _list.Children.Clear();
        _list.Children.AddRange(found.Select(Row));
        Choose(_chosen);
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up && _found.Count > 0)
        {
            e.Handled = true;
            Choose((_chosen + (e.Key == Key.Down ? 1 : _found.Count - 1)) % _found.Count);
        }
        else if (e.Key is Key.Enter)
        {
            e.Handled = true;
            if (_chosen > 0)
            {
                Chosen?.Invoke(_found[_chosen]);
            }
            else
            {
                Entered?.Invoke();
            }
        }
    }

    Button Row(SearchResult r)
    {
        var icon = Ui.Icon(IconOf(r.Kind), _ui.Accent, 14);
        icon.Width = 15;
        icon.Margin = new Thickness(0, 0, 12, 0);
        var title = _ui.Label(r.Kind == SearchKind.Answer ? 17 : 13, _ui.Text, FontWeight.Medium);
        title.Text = r.Title;
        var detail = _ui.Label(11, _ui.Secondary);
        detail.Text = r.Detail;
        detail.MaxWidth = 240;
        detail.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(detail, Dock.Right);
        var row = _ui.Plain(new DockPanel { Children = { icon, detail, title } }, $"{r.Title}, {r.Detail}", () => Chosen?.Invoke(r));
        AutomationProperties.SetName(row, $"{r.Title}, {r.Detail}");
        row.Focusable = false; // The keyboard stays in the box.
        row.Height = 32;
        row.Padding = new Thickness(12, 0);
        row.CornerRadius = new CornerRadius(10);
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return row;
    }

    void Choose(int index)
    {
        _chosen = index;
        for (int i = 0; i < _list.Children.Count; i++)
        {
            ((Button)_list.Children[i]).Background = i == index ? _ui.Hover : Brushes.Transparent;
        }
        if (index < _list.Children.Count)
        {
            _list.Children[index].BringIntoView();
        }
    }

    static string IconOf(SearchKind kind) => kind switch
    {
        SearchKind.App => Icons.Apps,
        SearchKind.Answer => Icons.Equals,
        SearchKind.Timer => Icons.Timer,
        SearchKind.Reminder => Icons.Bell,
        SearchKind.NewNote or SearchKind.Note => Icons.Pencil,
        SearchKind.Clip => Icons.Clipboard,
        SearchKind.File => Icons.File,
        SearchKind.Web => Icons.Search,
        _ => Icons.Bolt,
    };
}
