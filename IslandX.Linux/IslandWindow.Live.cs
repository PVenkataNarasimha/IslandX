using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>What stays on the closed island for a while: a running call, and the next meeting. And keyboard shortcuts.</summary>
partial class IslandWindow
{
    // Calls: an app that records from a microphone

    readonly CallClock _calls = new();
    IReadOnlySet<string>? _recording;
    bool _readingRecorders, _recordersAgain;

    /// <summary>Now and at every change of who records, or of the microphone.</summary>
    async void ReadRecorders()
    {
        if (!_s.CallTimer)
        {
            return;
        }
        _recordersAgain = true;
        if (_readingRecorders)
        {
            return;
        }
        _readingRecorders = true;
        while (_recordersAgain)
        {
            _recordersAgain = false;
            var outputs = await Command.RunAsync("pactl", "-f", "json", "list", "source-outputs");
            var sources = await Command.RunAsync("pactl", "list", "short", "sources");
            TrackCalls(Recorders.Read(outputs.Output, sources.Output));
            if (_calls.Any)
            {
                await _machine.Microphone.ReadAsync();
            }
        }
        _readingRecorders = false;
    }

    /// <summary>An app that recorded already when IslandX started isn't timed: how long it has isn't known.</summary>
    void TrackCalls(IReadOnlySet<string> now)
    {
        var at = DateTimeOffset.Now;
        foreach (string app in _recording?.Except(now) ?? [])
        {
            _calls.Stopped(app, at);
        }
        foreach (string app in _recording is null ? [] : now.Except(_recording))
        {
            _calls.Started(app, at);
        }
        _recording = now;
        ShowLive();
    }

    void MuteCall()
    {
        Show(Face.Compact);
        _machine.Microphone.ToggleMute();
    }

    // The next meeting

    static readonly TimeSpan CalendarAge = TimeSpan.FromMinutes(5);

    readonly HashSet<string> _announced = [];
    DesktopCalendar? _calendar;
    List<CalendarEvent>? _events;
    List<CalendarEvent> _upcoming = [];
    CalendarEvent? _meeting;
    string? _calendarProblem;
    (DateOnly From, int Days) _eventsRange;
    DateTimeOffset _eventsAt, _upcomingAt;
    bool _readingEvents, _readingUpcoming;

    DesktopCalendar Calendar => _calendar ??= new(_machine.Session);

    void ShowCalendar() => _dash.CalendarView.Show(_s.CalendarEnabled, _events, _calendarProblem);

    /// <summary>For the open Calendar page: reads its month when that is another one, or a while ago.</summary>
    async void RefreshCalendar()
    {
        var range = _dash.CalendarView.Range;
        if (!_s.CalendarEnabled)
        {
            (_events, _calendarProblem, _eventsAt) = (null, null, default);
            ShowCalendar();
            return;
        }
        if (_eventsRange != range)
        {
            (_events, _eventsAt) = (null, default);
        }
        ShowCalendar();
        if (_readingEvents || !IsOpen(DashPage.Calendar) || DateTimeOffset.Now - _eventsAt < CalendarAge)
        {
            return;
        }
        _readingEvents = true;
        _eventsRange = range;
        try
        {
            var from = new DateTimeOffset(range.From.ToDateTime(TimeOnly.MinValue));
            _events = await Calendar.GetAsync(from, new DateTimeOffset(range.From.AddDays(range.Days).ToDateTime(TimeOnly.MinValue)));
            _calendarProblem = null;
        }
        catch (InvalidOperationException e)
        {
            (_events, _calendarProblem) = (null, e.Message);
        }
        _readingEvents = false;
        _eventsAt = DateTimeOffset.Now; // Also when it failed: not again at once.
        RefreshCalendar(); // Shows them, or reads the month the user moved on to.
    }

    /// <summary>Once a minute, right on it: meetings start on one.</summary>
    async void RefreshMeeting()
    {
        var lead = TimeSpan.FromMinutes(_s.CalendarReminderMinutes);
        if (!_s.CalendarEnabled || !_s.CalendarReminders)
        {
            (_upcoming, _upcomingAt) = ([], default);
        }
        else if (!_readingUpcoming && DateTimeOffset.Now - _upcomingAt >= CalendarAge)
        {
            _readingUpcoming = true;
            var now = DateTimeOffset.Now;
            try
            {
                _upcoming = await Calendar.GetAsync(now, now + lead + CalendarAge + TimeSpan.FromMinutes(5));
            }
            catch (InvalidOperationException)
            {
                _upcoming = []; // The page says why.
            }
            _upcomingAt = now;
            _readingUpcoming = false;
        }
        _meeting = CalendarGrid.Countdown(_upcoming, DateTimeOffset.Now, lead);
        ShowLive();
        if (_meeting is { } m && _face == Face.Compact && _announced.Add(m.Key))
        {
            Say(Icons.Calendar, $"{ClipboardHistory.Preview(m.Subject, 50)} · {m.When(DateTimeOffset.Now)}", seconds: 8, click: () => OpenPage(DashPage.Calendar));
        }
    }

    void Join(Uri link)
    {
        Show(Face.Compact);
        Command.Open("xdg-open", link.AbsoluteUri);
    }

    /// <summary>The closed island shows the call, else the next meeting, else the song or the time.</summary>
    void ShowLive()
    {
        var now = DateTimeOffset.Now;
        double before = _compact.NeededWidth;
        var call = _calls.Current(now, out var ended);
        if (call is { } c)
        {
            bool muted = _machine.Microphone.Muted;
            _compact.SetLive(muted ? Icons.MicrophoneOff : Icons.Microphone, c.App, CallClock.Format(c.Elapsed), muted ? LiveTone.Bad : LiveTone.Busy);
        }
        else if (_meeting is { } m)
        {
            _compact.SetLive(Icons.Calendar, ClipboardHistory.Preview(m.Subject, 60), m.When(now), LiveTone.Accent);
        }
        else
        {
            _compact.SetLive(null);
        }
        if (_face == Face.Compact && before != _compact.NeededWidth)
        {
            Move();
        }
        UpdateSecondTimer();
        if (ended is { } e && call is null)
        {
            Say(Icons.Microphone, $"Call ended · {e.App} · {CallClock.Format(e.Length)}", seconds: 4);
        }
    }

    // Keyboard shortcuts: "islandx [action]", started by GNOME

    readonly CancellationTokenSource _stopListening = new();

    void OpenPage(DashPage page)
    {
        OpenDashboard();
        _dash.ShowPage(page);
    }

    void Run(string action)
    {
        const string Page = Shortcuts.PagePrefix;
        if (action.StartsWith(Page, StringComparison.Ordinal) && Enum.TryParse<DashPage>(action[Page.Length..], ignoreCase: true, out var page) && Enum.IsDefined(page))
        {
            if (IsOpen(page))
            {
                Show(Face.Compact);
            }
            else
            {
                OpenPage(page);
            }
            return;
        }
        switch (action)
        {
            case "open" when _face == Face.Dashboard: Show(Face.Compact); break;
            case "open": OpenDashboard(); break;
            case "capture": Capture(); break;
            case "hide": SetHidden(!_hidden); break;
            case "media.playpause": _players.PlayPause(); break;
            case "media.next": _players.Next(); break;
            case "media.previous": _players.Previous(); break;
            case "focus.toggle": ChangeFocus(ToggleFocus); Say(Icons.Timer, _focus.IsRunning ? "Focus timer started" : "Focus timer paused"); break;
            case "water.add": AddWater(1); Say(Icons.Glass, $"Water · {_water.Today(DateOnly.FromDateTime(DateTime.Now))} of {_s.WaterGoal} glasses"); break;
            case "mic.mute": MuteMicrophone(); break;
            case "message.flash": FlashMessage(); break;
            case "phone.pair": StartPairing(); break;
        }
    }

    /// <summary>The user's own message (Settings > Your message), in its colour; it can stay until the island is hovered or clicked.</summary>
    void FlashMessage()
    {
        string text = _s.MessageText.Trim();
        if (text.Length == 0)
        {
            Say(Icons.Pencil, "Type your message in Settings first", seconds: 3);
            return;
        }
        Show(Face.Compact); // Over an open island too: it was asked for.
        Say(Icons.Bell, text, _s.MessageUntilTaken ? TimeSpan.FromDays(1).TotalSeconds : _s.MessageSeconds, click: _s.MessageUntilTaken ? () => { } : null, color: _s.MessageColor);
    }

    /// <summary>A new note, starting with the text selected in the app in front, if any.</summary>
    async void Capture()
    {
        string selected = (await SelectedText.ReadAsync()).Trim();
        OpenPage(DashPage.Notes);
        _dash.NotesView.NewNote(selected.Length > 0 ? selected + "\n" : "");
    }

    async void MuteMicrophone()
    {
        var mic = _machine.Microphone;
        await mic.ReadAsync(); // Nothing follows it while no page or call shows it.
        if (mic.Level is null)
        {
            Say(Icons.MicrophoneOff, "No microphone");
            return;
        }
        mic.ToggleMute();
        Say(mic.Muted ? Icons.MicrophoneOff : Icons.Microphone, mic.Muted ? "Microphone muted" : "Microphone on");
    }
}
