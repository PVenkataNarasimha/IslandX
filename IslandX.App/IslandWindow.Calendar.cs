using System.Runtime.InteropServices;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Windows' calendar: the dashboard's Calendar page (read for the days it shows,
/// at most every 5 minutes), and reminders on the island before timed events.
/// </summary>
public partial class IslandWindow
{
    static readonly TimeSpan CalendarMaxAge = TimeSpan.FromMinutes(5);

    List<CalendarEvent>? _events;
    (DateOnly From, int Days) _eventsRange;
    string? _calendarError;
    DateTimeOffset _calendarFetched;
    bool _calendarLoading, _calendarWasEnabled;

    // Reminders: the next two hours are read every 15 minutes; one timer is armed for the next reminder.
    readonly DispatcherTimer _reminderRead = new() { Interval = TimeSpan.FromMinutes(15) };
    readonly DispatcherTimer _reminderDue = new();
    readonly HashSet<string> _reminded = [];
    List<CalendarEvent> _upcoming = [];

    void InitCalendar()
    {
        View.Dashboard.CalendarTurnOn += () => SettingsEdit?.Invoke(s => s.CalendarEnabled = true);
        View.Dashboard.CalendarRangeChanged += () => RefreshCalendar(DateTimeOffset.Now);
        _reminderRead.Tick += (_, _) => ReadUpcoming();
        _reminderDue.Tick += (_, _) => ShowDueReminder();
    }

    /// <summary>Starts or stops reminders after a settings change.</summary>
    void ApplyCalendar()
    {
        bool on = AppPackage.IsPackaged && _s.CalendarEnabled && _s.CalendarReminders;
        if (!on)
        {
            _reminderRead.Stop();
            _reminderDue.Stop();
            _upcoming = [];
            return;
        }
        if (!_reminderRead.IsEnabled)
        {
            _reminderRead.Start();
        }
        ReadUpcoming(); // The lead time may have changed.
    }

    /// <summary>Reads the calendar again soon (a test event was added, say).</summary>
    public void CalendarChanged()
    {
        _calendarFetched = default;
        RefreshCalendar(DateTimeOffset.Now);
        if (_reminderRead.IsEnabled)
        {
            ReadUpcoming();
        }
    }

    async void ReadUpcoming()
    {
        var now = DateTimeOffset.Now;
        try
        {
            _upcoming = await CalendarReader.GetAsync(now, TimeSpan.FromMinutes(_s.CalendarReminderMinutes) + _reminderRead.Interval + TimeSpan.FromMinutes(5));
        }
        catch (Exception e) when (e is InvalidOperationException or COMException or UnauthorizedAccessException)
        {
            _upcoming = []; // The page shows why; reminders just stay quiet.
        }
        ArmReminder();
    }

    void ArmReminder()
    {
        _reminderDue.Stop();
        if (!_reminderRead.IsEnabled)
        {
            return;
        }
        var now = DateTimeOffset.Now;
        if (CalendarGrid.NextReminder(_upcoming, now, TimeSpan.FromMinutes(_s.CalendarReminderMinutes), _reminded) is { } next)
        {
            _reminderDue.Interval = next.At - now + TimeSpan.FromMilliseconds(50);
            _reminderDue.Start();
        }
    }

    void ShowDueReminder()
    {
        _reminderDue.Stop();
        var now = DateTimeOffset.Now;
        if (CalendarGrid.NextReminder(_upcoming, now, TimeSpan.FromMinutes(_s.CalendarReminderMinutes), _reminded) is { } due && due.At <= now)
        {
            _reminded.Add(due.Event.Key);
            DiagnosticsLog.Set("calendar-reminder", new DiagResult(DiagState.Working, $"Showed a reminder at {DateTime.Now:t}."));
            PushActivity(new IslandActivity
            {
                Kind = "calendar",
                Priority = 3,
                Title = ClipboardHistory.Preview(due.Event.Subject, 120),
                Value = due.Event.When(now),
                Glyph = "",
                Duration = TimeSpan.FromSeconds(8),
            });
        }
        ArmReminder();
    }

    void RefreshCalendar(DateTimeOffset now)
    {
        var d = View.Dashboard;
        if (_s.CalendarEnabled != _calendarWasEnabled)
        {
            _calendarWasEnabled = _s.CalendarEnabled;
            (_events, _calendarError, _calendarFetched) = (null, null, default); // Off then on: read again.
        }
        if (!AppPackage.IsPackaged)
        {
            d.SetCalendar(null, "Windows gives calendars only to installed apps. Install IslandX with its installer to use this.", false, now);
            return;
        }
        if (!_s.CalendarEnabled)
        {
            d.SetCalendar(null, "Calendar is off. When on, IslandX reads your events from Windows' calendar on this PC. Nothing leaves your PC.", true, now);
            return;
        }
        var range = d.CalendarRange;
        if (range != _eventsRange)
        {
            _events = null; // Another day, week or month: read it.
            _calendarFetched = default;
        }
        if (d.Page == DashPage.Calendar && !_calendarLoading && now - _calendarFetched > CalendarMaxAge)
        {
            FetchCalendar(range);
        }
        d.SetCalendar(_events, _events is null ? _calendarError ?? "Reading your calendar…" : null, false, now);
    }

    async void FetchCalendar((DateOnly From, int Days) range)
    {
        _calendarLoading = true;
        _eventsRange = range; // Also on failure, so a refused read shows its message instead of retrying at once.
        try
        {
            var from = new DateTimeOffset(range.From.ToDateTime(TimeOnly.MinValue));
            _events = await CalendarReader.GetAsync(from, TimeSpan.FromDays(range.Days));
            _calendarError = null;
        }
        catch (InvalidOperationException e)
        {
            (_events, _calendarError) = (null, e.Message);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            (_events, _calendarError) = (null, $"Windows couldn't read the calendar: {e.Message}");
        }
        _calendarLoading = false;
        _calendarFetched = DateTimeOffset.Now;
        if (_dashboard)
        {
            if (View.Dashboard.CalendarRange != range)
            {
                _calendarFetched = default; // The user moved on while this was read.
            }
            RefreshCalendar(DateTimeOffset.Now);
        }
    }
}
