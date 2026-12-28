using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IslandX.App;

/// <summary>
/// Movement between dashboard pages: the new page slides in from the side its dock icon is on, and the
/// dock's highlight glides to that icon. Nothing moves while the dashboard is closed, or under Reduced
/// or Off motion.
/// </summary>
public partial class DashboardView
{
    const int PageMs = 240, DockMs = 280;
    const double PageShift = 28;

    readonly TranslateTransform _dockShift = new();
    Dictionary<DashPage, FrameworkElement> _pages = [];
    bool _reducedMotion;

    public void SetReducedMotion(bool reduced) => _reducedMotion = reduced;

    void InitMotion()
    {
        _pages = new()
        {
            [DashPage.Home] = HomePage,
            [DashPage.Focus] = FocusPage,
            [DashPage.ScreenTime] = ScreenPage,
            [DashPage.Clipboard] = ClipPage,
            [DashPage.Notes] = NotesPage,
            [DashPage.System] = SystemPage,
            [DashPage.Controls] = ControlsPage,
            [DashPage.Calendar] = CalendarPage,
            [DashPage.Notifications] = NotificationsPage,
            [DashPage.Message] = MessagePage,
            [DashPage.Weather] = WeatherPage,
            [DashPage.Units] = UnitsPage,
            [DashPage.Search] = SearchPage,
            [DashPage.Music] = MusicPage,
        };
        DockHighlight.RenderTransform = _dockShift;
        DockBar.SizeChanged += (_, _) => PlaceDockHighlight(glide: false);
    }

    /// <summary>The page on screen after a change: slides in from the right when it is further along the dock, else from the left.</summary>
    void SlidePage(DashPage from, DashPage to)
    {
        Motion.Stop(_pages[from]);
        if (IsVisible && !_reducedMotion)
        {
            Motion.SlideIn(_pages[to], DockIndex(to) > DockIndex(from) ? PageShift : -PageShift, PageMs);
        }
    }

    static int DockIndex(DashPage page) => Array.FindIndex(DockItems, d => d.Page == page);

    /// <summary>
    /// Puts the highlight behind the current page's icon. The dock shows its visible icons in equal cells,
    /// so the place follows from the count alone, also before the dock has been laid out again.
    /// </summary>
    void PlaceDockHighlight(bool glide)
    {
        var shown = DockBar.Children.Cast<UIElement>().Where(b => b.Visibility != Visibility.Collapsed).ToList();
        int at = shown.IndexOf(_dock[Page]);
        double width = DockBar.ActualWidth;
        DockHighlight.Visibility = Vis(at >= 0 && width > 0);
        if (at < 0 || width <= 0)
        {
            return;
        }
        double cell = width / shown.Count, before = _dockShift.X;
        DockHighlight.Width = Math.Max(0, cell - 2); // As the icons' own 1 DIP margins.
        _dockShift.BeginAnimation(TranslateTransform.XProperty, null);
        _dockShift.X = at * cell + 1;
        if (glide && IsVisible && !_reducedMotion && before != _dockShift.X)
        {
            _dockShift.BeginAnimation(TranslateTransform.XProperty, Motion.Ease(before, _dockShift.X, DockMs));
        }
    }
}
