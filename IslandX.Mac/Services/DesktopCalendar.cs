using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// The calendars of macOS's own Calendar app, with the accounts added in macOS's settings (EventKit). macOS asks
/// the user the first time. IslandX never changes them.
/// </summary>
sealed class DesktopCalendar(Machine machine)
{
    const nint Events = 0, NotAsked = 0, Full = 3;
    const string Refused = "macOS doesn't let IslandX see your calendars. Allow it in System Settings > Privacy & Security > Calendars.";

    readonly Machine _machine = machine;
    nint _store;

    /// <summary>The events in this time, the earliest first.</summary>
    /// <exception cref="InvalidOperationException">The user didn't allow it; the message says so.</exception>
    public async Task<List<CalendarEvent>> GetAsync(DateTimeOffset from, DateTimeOffset to)
    {
        if (_store == 0)
        {
            NativeLibrary.Load("/System/Library/Frameworks/EventKit.framework/EventKit");
            _store = ObjC.Call(ObjC.Call(ObjC.Class("EKEventStore"), "alloc"), "init");
        }
        if (Status == NotAsked)
        {
            await AskAsync();
        }
        return Status == Full ? await Task.Run(() => Read(from, to)) : throw new InvalidOperationException(Refused);
    }

    static nint Status => ObjC.Call(ObjC.Class("EKEventStore"), "authorizationStatusForEntityType:", Events);

    async Task AskAsync()
    {
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        nint then = ObjC.Block(_ => answered.TrySetResult());
        if (ObjC.Knows(_store, "requestFullAccessToEventsWithCompletion:")) // From macOS 14 on.
        {
            ObjC.Call(_store, "requestFullAccessToEventsWithCompletion:", then);
        }
        else
        {
            ObjC.Call(_store, "requestAccessToEntityType:completion:", Events, then);
        }
        await answered.Task;
        ObjC.Call(_store, "reset"); // It was made before IslandX was allowed to see anything.
    }

    List<CalendarEvent> Read(DateTimeOffset from, DateTimeOffset to)
    {
        using var pool = new ObjC.Pool();
        nint filter = ObjC.Call(_store, "predicateForEventsWithStartDate:endDate:calendars:", Date(from), Date(to), 0);
        return [.. ObjC.Items(ObjC.Call(_store, "eventsMatchingPredicate:", filter)).Select(ToEvent).OrderBy(e => e.Start)];
    }

    static nint Date(DateTimeOffset at) => ObjC.CallDouble(ObjC.Class("NSDate"), "dateWithTimeIntervalSince1970:", at.ToUnixTimeMilliseconds() / 1000.0);

    static CalendarEvent ToEvent(nint e)
    {
        string Text(string name) => ObjC.Text(ObjC.Call(e, name));
        DateTimeOffset At(string name) => DateTimeOffset.FromUnixTimeMilliseconds((long)(ObjC.Double(ObjC.Call(e, name), "timeIntervalSince1970") * 1000)).ToLocalTime();
        var (start, end, allDay) = (At("startDate"), At("endDate"), ObjC.Is(e, "isAllDay"));
        // An event for whole days ends a second before midnight.
        var length = allDay ? TimeSpan.FromDays(Math.Max(1, Math.Ceiling((end - start).TotalDays))) : end - start;
        string link = ObjC.Text(ObjC.Call(ObjC.Call(e, "URL"), "absoluteString"));
        return new(Text("title"), start, length, allDay, Text("location"), $"{link}\n{Text("notes")}".Trim(), ObjC.Text(ObjC.Call(ObjC.Call(e, "calendar"), "title")));
    }
}
