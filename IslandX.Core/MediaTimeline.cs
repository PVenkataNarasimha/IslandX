namespace IslandX.Core;

/// <summary>
/// A track's position as the player last reported it. Players report it only
/// now and then (on play, pause, seek), so the current position is worked
/// out from the time of that report.
/// </summary>
public readonly record struct MediaTimeline(TimeSpan Position, TimeSpan Duration, DateTimeOffset Updated, bool Playing, double Rate = 1)
{
    public bool HasDuration => Duration > TimeSpan.Zero;

    public TimeSpan At(DateTimeOffset now)
    {
        TimeSpan pos = Position;
        // Some players never fill in the report time (it stays at year 1601): don't extrapolate from that.
        if (Playing && Updated.Year > 2000 && now > Updated)
        {
            double rate = double.IsFinite(Rate) && Rate > 0 ? Rate : 1;
            pos += TimeSpan.FromTicks((long)((now - Updated).Ticks * rate));
        }
        if (pos < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }
        return HasDuration && pos > Duration ? Duration : pos;
    }

    /// <summary>0..1, or 0 when the player gives no duration (a live stream).</summary>
    public double Fraction(DateTimeOffset now) => HasDuration ? At(now) / Duration : 0;

    /// <summary>"3:07", or "1:02:09" from one hour.</summary>
    public static string Format(TimeSpan t)
    {
        if (t < TimeSpan.Zero)
        {
            t = TimeSpan.Zero;
        }
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}

public static class MediaApps
{
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge"] = "Microsoft Edge",
        ["chrome"] = "Google Chrome",
        ["spotify"] = "Spotify",
        ["vlc"] = "VLC",
        ["brave"] = "Brave",
        ["opera"] = "Opera",
        ["foobar2000"] = "foobar2000",
        ["musicbee"] = "MusicBee",
        ["Microsoft.ZuneMusic"] = "Media Player",
        ["Microsoft.ZuneVideo"] = "Films & TV",
        ["SpotifyAB.SpotifyMusic"] = "Spotify",
    };

    static readonly string[] Browsers = ["msedge", "chrome", "brave", "opera", "firefox", "chromium", "vivaldi", "arc", "browser", "thebrowsercompany.arc"];

    /// <summary>
    /// True for a web browser's media session. Firefox reports a hex hash of its folder, so an
    /// all-hex id counts as a browser too.
    /// </summary>
    public static bool IsBrowser(string? appId)
    {
        string id = (appId ?? "").Trim();
        int bang = id.IndexOf('!');
        if (bang >= 0)
        {
            id = id[..bang];
        }
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            id = id[..^4];
        }
        id = WindowsPath.FileName(id);
        if (id.Length >= 8 && id.All(Uri.IsHexDigit))
        {
            return true;
        }
        return Browsers.Any(b => id.Equals(b, StringComparison.OrdinalIgnoreCase)
                                 || id.StartsWith(b + "_", StringComparison.OrdinalIgnoreCase)
                                 || id.StartsWith("Microsoft.MicrosoftEdge", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A readable name from a media session's app id, for when Windows can't
    /// name the app: "Spotify.exe" -> "Spotify", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" -> "Spotify".
    /// "" when the id is meaningless (Firefox uses a hash of its install folder).
    /// </summary>
    public static string FriendlyName(string? appId)
    {
        string id = (appId ?? "").Trim();
        int bang = id.IndexOf('!');
        if (bang >= 0)
        {
            id = id[..bang]; // Packaged app: "Family_PublisherId!AppId".
            int underscore = id.LastIndexOf('_');
            if (underscore > 0)
            {
                id = id[..underscore];
            }
        }
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            id = id[..^4];
        }
        id = WindowsPath.FileName(id);
        if (Known.TryGetValue(id, out var name))
        {
            return name;
        }
        if (id.Length == 0 || id.All(Uri.IsHexDigit))
        {
            return "";
        }
        int dot = id.LastIndexOf('.');
        if (dot >= 0 && dot < id.Length - 1)
        {
            id = id[(dot + 1)..]; // "Publisher.AppName" -> "AppName".
        }
        return char.ToUpperInvariant(id[0]) + id[1..];
    }
}
