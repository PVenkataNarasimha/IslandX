using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IslandX.Core;

/// <summary>Stable: published releases only. Preview: pre-releases too (only when the user picks it).</summary>
public enum UpdateChannel { Stable, Preview }

/// <summary>
/// Where updates come from: one GitHub repository's Releases. The values are set once,
/// in Directory.Build.props (IslandXGitHubOwner / IslandXGitHubRepo), and reach the app as
/// assembly metadata; nothing else in the code names the repository.
/// </summary>
public sealed record UpdateConfig(string Owner, string Repo)
{
    static readonly Regex Name = new("^[A-Za-z0-9_.-]{1,100}$");

    public bool IsValid => Name.IsMatch(Owner) && Name.IsMatch(Repo);

    /// <summary>The newest releases, newest first (one request covers both channels).</summary>
    public string ReleasesApi => $"https://api.github.com/repos/{Owner}/{Repo}/releases?per_page=15";

    public string ReleasesPage => $"https://github.com/{Owner}/{Repo}/releases";
}

public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256);

/// <param name="Version">From the tag (v1.2.3); always 4 parts, the last 0 (as in the MSIX version).</param>
public sealed record ReleaseInfo(
    Version Version, string Tag, string Title, string Notes, bool Prerelease, DateTimeOffset Published,
    IReadOnlyList<ReleaseAsset> Assets, string PageUrl)
{
    /// <summary>"1.2.3"</summary>
    public string VersionText => Releases.Text(Version);

    /// <summary>The update package: IslandX-1.2.3.msix. Never the source code archive.</summary>
    public ReleaseAsset? Package => Assets.FirstOrDefault(a => a.Name.Equals($"IslandX-{VersionText}.msix", StringComparison.OrdinalIgnoreCase));

    /// <summary>The Ubuntu package: islandx_1.2.3_amd64.deb (from 0.20.0 on).</summary>
    public ReleaseAsset? Deb => Assets.FirstOrDefault(a => a.Name.Equals($"islandx_{VersionText}_amd64.deb", StringComparison.OrdinalIgnoreCase));

    /// <summary>The Mac app for a processor, "arm64" (Apple's own) or "x64" (Intel): IslandX-1.2.3-mac-arm64.dmg.</summary>
    public ReleaseAsset? Dmg(string processor) => Assets.FirstOrDefault(a => a.Name.Equals($"IslandX-{VersionText}-mac-{processor}.dmg", StringComparison.OrdinalIgnoreCase));

    /// <summary>The SHA-256 checksum file of <see cref="Package"/>: IslandX-1.2.3.msix.sha256.</summary>
    public ReleaseAsset? Checksum => Assets.FirstOrDefault(a => a.Name.Equals($"IslandX-{VersionText}.msix.sha256", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Reading GitHub's release list and choosing the update. Everything from the network is untrusted.</summary>
public static class Releases
{
    /// <summary>Largest package accepted (the app is about 70 MB).</summary>
    public const long MaxPackageBytes = 300L * 1024 * 1024;

    static readonly Regex Tag = new(@"^v?(\d{1,5})\.(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?$");
    static readonly Regex Hex64 = new(@"\b([0-9a-fA-F]{64})\b");

    /// <summary>"v0.16.1" or "0.16.1" (or 4 parts with the last 0). Anything else is not a release IslandX installs.</summary>
    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        var m = Tag.Match((tag ?? "").Trim());
        if (!m.Success || (m.Groups[4].Success && m.Groups[4].Value != "0"))
        {
            return false;
        }
        version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), 0);
        return true;
    }

    /// <summary>Any version as 4 parts (missing parts 0), so 0.16.1 equals 0.16.1.0.</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    public static string Text(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";

    /// <summary>
    /// The installed package's full name ("IslandX_0.18.1.0_x64__fqzd5k541yzg0") at another version: the exact
    /// identity an update must have (same name, architecture and publisher). Null if the name isn't in that form.
    /// </summary>
    public static string? UpdateFullName(string installedFullName, Version version)
    {
        string[] parts = installedFullName.Split('_'); // Name, version, architecture, resource id, publisher id.
        if (parts.Length != 5 || !Version.TryParse(parts[1], out _) || parts[0].Length == 0 || parts[4].Length == 0)
        {
            return null;
        }
        var v = Normalize(version);
        parts[1] = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        return string.Join('_', parts);
    }

    /// <summary>Only HTTPS links to GitHub and its download hosts.</summary>
    /// <param name="allowLoopback">Only for a local test feed: also links to this PC.</param>
    public static bool IsTrustedUrl(string? url, bool allowLoopback = false) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && ((uri.Scheme == Uri.UriSchemeHttps && IsTrustedHost(uri.Host)) || (allowLoopback && uri.IsLoopback && uri.Scheme is "http" or "https"));

    public static bool IsTrustedHost(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>The first 64-digit hex value in a checksum file ("&lt;hash&gt;  file.msix" or just the hash), lower case.</summary>
    public static string? ParseSha256(string? text)
    {
        var m = Hex64.Match(text ?? "");
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    /// <summary>
    /// Releases from GitHub's JSON (a list, or one release). Drafts, tags that aren't versions,
    /// and assets with untrusted links are left out. Throws <see cref="JsonException"/> on malformed JSON.
    /// </summary>
    public static List<ReleaseInfo> Parse(string json, bool allowLoopback = false)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        var list = new List<ReleaseInfo>();
        foreach (var r in items)
        {
            if (r.ValueKind != JsonValueKind.Object || Bool(r, "draft") || !TryParseVersion(Str(r, "tag_name"), out var version))
            {
                continue;
            }
            var assets = new List<ReleaseAsset>();
            if (r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in a.EnumerateArray())
                {
                    string url = Str(asset, "browser_download_url");
                    string name = Str(asset, "name");
                    long size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : -1;
                    // GitHub reports "sha256:<hex>" for assets uploaded since 2025.
                    string? digest = Str(asset, "digest") is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? ParseSha256(d[7..]) : null;
                    if (name.Length is > 0 and <= 200 && IsTrustedUrl(url, allowLoopback))
                    {
                        assets.Add(new ReleaseAsset(name, url, size, digest));
                    }
                }
            }
            string page = Str(r, "html_url");
            list.Add(new ReleaseInfo(version, Str(r, "tag_name"), Limit(Str(r, "name"), 200), Limit(Str(r, "body"), 20_000),
                Bool(r, "prerelease"),
                DateTimeOffset.TryParse(Str(r, "published_at"), out var at) ? at : DateTimeOffset.MinValue,
                assets, IsTrustedUrl(page) ? page : ""));
        }
        return list;
    }

    /// <summary>
    /// The update to offer: the highest version above the installed one that has a package
    /// of the right size. Stable never offers a pre-release. Never a lower version (no downgrades).
    /// </summary>
    /// <param name="package">Which asset is the package: the Windows one when null.</param>
    public static ReleaseInfo? Pick(IEnumerable<ReleaseInfo> releases, UpdateChannel channel, Version installed, Func<ReleaseInfo, ReleaseAsset?>? package = null)
    {
        var current = Normalize(installed);
        package ??= r => r.Package;
        return releases
            .Where(r => channel == UpdateChannel.Preview || !r.Prerelease)
            .Where(r => r.Version > current && package(r) is { Size: > 0 and <= MaxPackageBytes })
            .OrderByDescending(r => r.Version)
            .FirstOrDefault();
    }

    /// <summary>The newest release of the channel, whether or not it is newer (to show "latest available").</summary>
    public static ReleaseInfo? Latest(IEnumerable<ReleaseInfo> releases, UpdateChannel channel) =>
        releases.Where(r => channel == UpdateChannel.Preview || !r.Prerelease).OrderByDescending(r => r.Version).FirstOrDefault();

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    static string Limit(string s, int max) => s.Length <= max ? s : s[..max];
}

/// <summary>Result of asking GitHub for releases. <see cref="PausedUntil"/> is set when GitHub's rate limit was hit.</summary>
public sealed record UpdateCheck(List<ReleaseInfo>? Releases, string? Error, DateTimeOffset? PausedUntil);

/// <summary>Asking GitHub for the release list: no account or token, and no personal data is sent.</summary>
public static class ReleaseFeed
{
    /// <summary>A client for it, with a user agent that names no one.</summary>
    public static HttpClient NewClient(HttpMessageHandler handler, TimeSpan timeout)
    {
        var http = new HttpClient(handler) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("IslandX-Updater", "1"));
        return http;
    }

    /// <param name="feed">A local test feed instead of GitHub (see <see cref="TestFeed"/>), or null.</param>
    public static async Task<UpdateCheck> CheckAsync(HttpClient http, UpdateConfig config, string? feed, CancellationToken cancel)
    {
        if (!config.IsValid)
        {
            return new(null, "The update source isn't configured.", null);
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, feed ?? config.ReleasesApi);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests && RateLimitReset(response) is { } reset)
            {
                return new(null, $"GitHub's limit for anonymous checks was reached. Checking again after {reset.ToLocalTime():t}.", reset);
            }
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new(null, "No releases found. The repository may be private or have no releases yet.", null);
            }
            if (!response.IsSuccessStatusCode)
            {
                return new(null, $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}.", null);
            }
            if (response.Content.Headers.ContentLength > 5_000_000)
            {
                return new(null, "GitHub's answer was unexpectedly large.", null);
            }
            string json = await response.Content.ReadAsStringAsync(cts.Token);
            return new(Releases.Parse(json, allowLoopback: feed is not null), null, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            return new(null, e is TaskCanceledException ? "GitHub didn't answer in time." : $"Couldn't reach GitHub: {e.Message}", null);
        }
    }

    static DateTimeOffset? RateLimitReset(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return DateTimeOffset.UtcNow + delta;
        }
        if (response.Headers.TryGetValues("x-ratelimit-remaining", out var left) && left.FirstOrDefault() == "0"
            && response.Headers.TryGetValues("x-ratelimit-reset", out var reset) && long.TryParse(reset.FirstOrDefault(), out long epoch))
        {
            return DateTimeOffset.FromUnixTimeSeconds(epoch);
        }
        return null;
    }

    /// <summary>
    /// For testing the whole update path without publishing: a file "update-test-feed.txt" in the
    /// settings folder naming a release list on this PC (http://127.0.0.1 or localhost only).
    /// </summary>
    public static string? TestFeed(string folder)
    {
        try
        {
            string path = Path.Combine(folder, "update-test-feed.txt");
            if (File.Exists(path) && Uri.TryCreate(File.ReadAllText(path).Trim(), UriKind.Absolute, out var uri) && uri.IsLoopback)
            {
                return uri.ToString();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // No test feed.
        }
        return null;
    }
}

public sealed record UpdateHistoryEntry(DateTimeOffset At, string Version, string Result);

/// <summary>What the updater remembers between runs (updates.json): history, last check, rate-limit pause.</summary>
public sealed class UpdateState
{
    public List<UpdateHistoryEntry> History { get; set; } = [];
    public DateTimeOffset? LastCheck { get; set; }

    /// <summary>The newest version seen at the last check, "" when none.</summary>
    public string LatestVersion { get; set; } = "";

    /// <summary>GitHub's rate limit: no automatic check before this time.</summary>
    public DateTimeOffset? PausedUntil { get; set; }

    /// <summary>The version that ran last time; a different one now means an update was installed.</summary>
    public string LastRunVersion { get; set; } = "";

    /// <summary>The version being installed right now; still set at the next start means the install didn't complete.</summary>
    public string Pending { get; set; } = "";

    /// <summary>The version whose island alert was shown, so it shows once.</summary>
    public string AnnouncedVersion { get; set; } = "";

    public void Add(UpdateHistoryEntry entry)
    {
        History.Insert(0, entry);
        if (History.Count > 30)
        {
            History.RemoveRange(30, History.Count - 30);
        }
    }

    /// <summary>Records a change of version since the last run (installed by IslandX or by hand). Returns true if there was one.</summary>
    public bool NoteRunning(string version, DateTimeOffset now)
    {
        if (LastRunVersion == version)
        {
            return false;
        }
        bool changed = LastRunVersion.Length > 0;
        if (changed)
        {
            Add(new UpdateHistoryEntry(now, version, $"Installed (was {LastRunVersion})"));
        }
        LastRunVersion = version;
        return changed;
    }
}
