using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Other apps' notifications (opt-in, installed version only): shown on the
/// island unless quiet, kept in a memory-only history, with muted apps ignored.
/// </summary>
public partial class IslandWindow
{
    NotificationWatcher? _notifications;
    WindowsFocus? _windowsFocus;
    bool _notificationsStarting;
    readonly NotificationHistory _history = new();

    /// <summary>Why notifications aren't shown, or null when they work or are off. For the settings page.</summary>
    public string? NotificationProblem { get; private set; }
    public event Action? NotificationProblemChanged;

    /// <summary>Quiet now: IslandX's own switch, Windows' Focus, or a running focus round, when those options are on.</summary>
    public bool NotificationsQuietNow => _s.NotificationsQuiet || (_s.NotificationsQuietWithFocus && WindowsFocusActive)
        || (_s.NotificationsQuietDuringFocus && Focusing);

    public bool WindowsFocusSupported => _windowsFocus?.IsSupported == true;
    public bool WindowsFocusActive => _windowsFocus?.IsActive == true;

    async void ApplyNotifications()
    {
        if (!_s.NotificationsEnabled)
        {
            StopNotifications();
            _history.Clear();
            UpdateUnreadDot();
            SetNotificationProblem(null);
            return;
        }
        if (!_s.NotificationHistory)
        {
            _history.Clear();
            UpdateUnreadDot();
        }
        foreach (string app in _s.NotificationMutedApps)
        {
            _history.RemoveApp(app);
        }
        UpdateUnreadDot();
        RefreshNotificationsPage();
        if (_windowsFocus is null)
        {
            _windowsFocus = new WindowsFocus();
            _windowsFocus.Changed += () => Dispatcher.BeginInvoke(() => RefreshNotificationsPage());
        }
        if (_notifications is not null || _notificationsStarting)
        {
            return;
        }
        _notificationsStarting = true;
        var (watcher, error) = await NotificationWatcher.StartAsync();
        _notificationsStarting = false;
        if (watcher is not null && !_s.NotificationsEnabled)
        {
            watcher.Dispose(); // Turned off while Windows was asked.
            return;
        }
        _notifications = watcher;
        if (watcher is not null)
        {
            watcher.Arrived += n => Dispatcher.BeginInvoke(() => ShowNotification(n));
        }
        SetNotificationProblem(error);
    }

    void SetNotificationProblem(string? problem)
    {
        NotificationProblem = problem;
        NotificationProblemChanged?.Invoke();
    }

    void ShowNotification(IncomingNotification n)
    {
        if (_notifications is null)
        {
            return;
        }
        // Real proof the listener works. The app name only: content is never logged.
        DiagnosticsLog.Set("notifications", new DiagResult(DiagState.Working,
            $"Received a notification{(n.App.Length > 0 ? " from " + n.App : "")} at {DateTime.Now:t}."));
        if (NotificationHistory.IsMuted(_s.NotificationMutedApps, n.App))
        {
            return;
        }
        if (n.App == "IslandX" && n.Title == ReminderNotification.Title)
        {
            return; // IslandX's own reminder: the island shows it already.
        }
        // Quiet; or full screen, presentation or locked, when Windows holds its own banners back too.
        bool banner = !NotificationsQuietNow && NotificationWatcher.WindowsAcceptsNotifications();
        if (_s.NotificationHistory)
        {
            // Only a notification that couldn't pop up leaves the unread dot: one shown on the island was seen.
            _history.Add(new NotificationRecord(n.App, n.Title, n.Body, DateTimeOffset.Now, n.Icon), unread: !banner);
            if (_dashboard && View.Dashboard.Page == DashPage.Notifications)
            {
                _history.MarkRead(); // Seen as it arrives.
            }
            RefreshNotificationsPage();
            UpdateUnreadDot();
        }
        if (!banner)
        {
            return;
        }
        string text = n.Body.Length > 0 ? $"{n.Title}: {n.Body}" : n.Title;
        PushActivity(new IslandActivity
        {
            Kind = "notification",
            Priority = 2,
            Title = ClipboardHistory.Preview(text, 120),
            Value = ClipboardHistory.Preview(n.App, 18),
            Glyph = "",
            Duration = TimeSpan.FromSeconds(_s.NotificationSeconds),
        });
    }

    /// <summary>Shows a real Windows notification from IslandX. Returns why it couldn't, or null.</summary>
    public string? SendTestNotification() =>
        !_s.NotificationsEnabled ? "Turn notifications on first."
        : _notifications is null ? NotificationProblem ?? "IslandX isn't listening yet."
        : NotificationWatcher.ShowTest();

    void MuteApp(string app)
    {
        if (app.Length > 0)
        {
            SettingsEdit?.Invoke(s => s.NotificationMutedApps = [.. s.NotificationMutedApps, app]);
        }
    }

    void RefreshNotificationsPage()
    {
        if (_dashboard && View.Dashboard.Page == DashPage.Notifications)
        {
            _history.MarkRead();
            UpdateUnreadDot();
            View.Dashboard.SetNotifications(_history, _s.NotificationsEnabled, NotificationProblem, NotificationsQuietNow,
                _s.NotificationsQuiet, WindowsFocusActive && _s.NotificationsQuietWithFocus, _s.NotificationHistory, DateTimeOffset.Now);
        }
    }

    void UpdateUnreadDot() => View.SetUnread(_history.Unread > 0);

    void StopNotifications()
    {
        _notifications?.Dispose();
        _notifications = null;
        _windowsFocus?.Dispose();
        _windowsFocus = null;
    }
}
