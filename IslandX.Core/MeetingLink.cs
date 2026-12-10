using System.Text.RegularExpressions;

namespace IslandX.Core;

/// <summary>An online meeting's join link, found in an event's location or notes.</summary>
public sealed partial record MeetingLink(string Service, Uri Uri)
{
    // Only https links on these hosts are opened: a calendar invite is someone else's text.
    static readonly (string Host, string Service)[] Services =
    [
        ("teams.microsoft.com", "Teams"),
        ("teams.live.com", "Teams"),
        ("zoom.us", "Zoom"),
        ("meet.google.com", "Meet"),
        ("webex.com", "Webex"),
    ];

    /// <summary>The first meeting link in the location, then the notes; null when there is none.</summary>
    public static MeetingLink? Find(CalendarEvent e) => Find(e.Location) ?? Find(e.Details);

    public static MeetingLink? Find(string text)
    {
        foreach (Match m in Urls().Matches(text))
        {
            if (!Uri.TryCreate(m.Value.TrimEnd('.', ',', ';', ':', ')', ']', '>', '"', '\''), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                continue;
            }
            foreach (var (host, service) in Services)
            {
                if (uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase))
                {
                    return new(service, uri);
                }
            }
        }
        return null;
    }

    [GeneratedRegex(@"https://[^\s<>""]+", RegexOptions.IgnoreCase)]
    private static partial Regex Urls();
}
