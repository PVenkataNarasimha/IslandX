using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using IslandX.Core;
using Windows.ApplicationModel.Appointments;

namespace IslandX.Services;

/// <summary>
/// Reads events from Windows' calendar store (AppointmentStore): the accounts
/// added to Windows' Calendar / Outlook (People and Calendar data). Needs
/// package identity and the user's permission (Settings > Privacy and
/// security > Calendar). Accounts only the new Outlook knows about may not be
/// in that store. The only thing IslandX writes is its own "IslandX" calendar,
/// for the test event.
/// </summary>
public static partial class CalendarReader
{
    const string OwnCalendar = "IslandX";
    public const string TestSubject = "IslandX test event";

    /// <summary>Events overlapping [from, from + span), sorted; throws InvalidOperationException with a message for the user.</summary>
    public static async Task<List<CalendarEvent>> GetAsync(DateTimeOffset from, TimeSpan span)
    {
        var store = await OpenAsync(AppointmentStoreAccessType.AllCalendarsReadOnly);
        var options = new FindAppointmentsOptions { MaxCount = 300 };
        foreach (var p in new[] { AppointmentProperties.Subject, AppointmentProperties.StartTime, AppointmentProperties.Duration, AppointmentProperties.AllDay,
            AppointmentProperties.Location, AppointmentProperties.Details, AppointmentProperties.DetailsKind })
        {
            options.FetchProperties.Add(p);
        }
        var found = await store.FindAppointmentsAsync(from, span, options);
        var calendars = new Dictionary<string, string>();
        var events = new List<CalendarEvent>();
        foreach (var a in found)
        {
            if (!calendars.TryGetValue(a.CalendarId, out string? name))
            {
                try
                {
                    name = (await store.GetAppointmentCalendarAsync(a.CalendarId))?.DisplayName ?? "";
                }
                catch (COMException)
                {
                    name = "";
                }
                calendars[a.CalendarId] = name;
            }
            events.Add(new CalendarEvent(string.IsNullOrWhiteSpace(a.Subject) ? "(No title)" : a.Subject.Trim(), a.StartTime, a.Duration, a.AllDay,
                a.Location?.Trim() ?? "", PlainText(a.Details, a.DetailsKind == AppointmentDetailsKind.Html), name));
        }
        return events.OrderBy(e => !e.AllDay).ThenBy(e => e.Start).ToList();
    }

    static async Task<AppointmentStore> OpenAsync(AppointmentStoreAccessType access)
    {
        if (!AppPackage.IsPackaged)
        {
            throw new InvalidOperationException("Windows gives calendars only to installed apps. Install IslandX with its installer to use this.");
        }
        AppointmentStore? store;
        try
        {
            store = await AppointmentManager.RequestStoreAsync(access);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            store = null;
        }
        return store ?? throw new InvalidOperationException("Windows didn't allow IslandX to use your calendar. Allow it in Settings > Privacy and security > Calendar.");
    }

    /// <summary>Notes as plain text, at most 2000 characters (Outlook stores HTML).</summary>
    static string PlainText(string? details, bool html)
    {
        string text = details ?? "";
        if (html)
        {
            text = WebUtility.HtmlDecode(Tags().Replace(BlockEnds().Replace(text, "\n"), ""));
        }
        text = BlankLines().Replace(text.Replace("\r", ""), "\n\n").Trim();
        return text.Length > 2000 ? text[..2000] + "…" : text;
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"<(br|/p|/div|/li)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnds();

    [GeneratedRegex(@"\n\s*\n+")]
    private static partial Regex BlankLines();

    /// <summary>
    /// Adds "IslandX test event" to IslandX's own calendar, starting at
    /// <paramref name="start"/> for 10 minutes, replacing an earlier one. Throws
    /// InvalidOperationException with a message for the user.
    /// </summary>
    public static async Task AddTestEventAsync(DateTimeOffset start)
    {
        var calendar = await OwnCalendarAsync(create: true);
        await RemoveTestEventsAsync(calendar!);
        await calendar!.SaveAppointmentAsync(new Appointment
        {
            Subject = TestSubject,
            StartTime = start,
            Duration = TimeSpan.FromMinutes(10),
            Location = "https://meet.google.com/", // Shows the Join button; opens Meet's home page, no meeting.
            Details = "Added by IslandX to check that it can read your calendar and remind you. Remove it in IslandX Settings > Calendar.",
        });
    }

    /// <summary>Removes the test events (and nothing else). Returns how many.</summary>
    public static async Task<int> RemoveTestEventsAsync() =>
        await OwnCalendarAsync(create: false) is { } calendar ? await RemoveTestEventsAsync(calendar) : 0;

    static async Task<int> RemoveTestEventsAsync(AppointmentCalendar calendar)
    {
        var options = new FindAppointmentsOptions();
        options.FetchProperties.Add(AppointmentProperties.Subject);
        int removed = 0;
        foreach (var a in await calendar.FindAppointmentsAsync(DateTimeOffset.Now.AddYears(-1), TimeSpan.FromDays(800), options))
        {
            if (a.Subject == TestSubject)
            {
                await calendar.DeleteAppointmentAsync(a.LocalId);
                removed++;
            }
        }
        return removed;
    }

    static async Task<AppointmentCalendar?> OwnCalendarAsync(bool create)
    {
        var store = await OpenAsync(AppointmentStoreAccessType.AppCalendarsReadWrite);
        var mine = (await store.FindAppointmentCalendarsAsync()).FirstOrDefault(c => c.DisplayName == OwnCalendar);
        return mine ?? (create ? await store.CreateAppointmentCalendarAsync(OwnCalendar) : null);
    }
}
