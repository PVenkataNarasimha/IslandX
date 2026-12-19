using System.Net;
using System.Reflection;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// Looks for a new IslandX on GitHub's release list now and then, and remembers what it found in updates.json.
/// It never downloads or installs anything: Ubuntu installs a .deb only with the user's password.
/// </summary>
sealed class UpdateWatcher : IDisposable
{
    static readonly TimeSpan Every = TimeSpan.FromHours(6), FirstAfter = TimeSpan.FromMinutes(1);
    static readonly string StatePath = Path.Combine(SettingsStore.DefaultDirectory, "updates.json");

    readonly HttpClient _http = ReleaseFeed.NewClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }, TimeSpan.FromSeconds(40));
    readonly CancellationTokenSource _stop = new();
    readonly UpdateConfig _config = ReadConfig();
    readonly string? _feed = ReleaseFeed.TestFeed(SettingsStore.DefaultDirectory);
    readonly DateTime _started = DateTime.UtcNow;
    readonly UpdateState _state = SafeFile.Read<UpdateState>(StatePath) ?? new();
    bool _checking;

    public static Version Installed { get; } = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0, 0);

    /// <summary>A newer version, found at the last check; null when there is none or it wasn't asked.</summary>
    public ReleaseInfo? Available { get; private set; }

    /// <summary>What the last check found, in words, for Settings.</summary>
    public string Status { get; private set; } = "";

    /// <summary>The last check ended, with or without a new version.</summary>
    public event Action? Checked;

    /// <summary>A new version the user wasn't told of yet.</summary>
    public event Action<ReleaseInfo>? Found;

    /// <summary>The version that ran before this one, when IslandX was updated since; once.</summary>
    public string? UpdatedFrom()
    {
        string before = _state.LastRunVersion;
        if (!_state.NoteRunning(Releases.Text(Installed), DateTimeOffset.Now))
        {
            return null;
        }
        SafeFile.Write(StatePath, _state);
        return before;
    }

    /// <summary>Asks GitHub when it is time: a minute after the start, then every six hours (also across restarts).</summary>
    public void CheckIfDue(IslandSettings s)
    {
        var now = DateTimeOffset.Now;
        if (s.UpdatesAutoCheck && DateTime.UtcNow - _started >= FirstAfter && !(now - _state.LastCheck < Every) && !(_state.PausedUntil > now))
        {
            _ = CheckAsync(s.UpdateChannel);
        }
    }

    public async Task CheckAsync(UpdateChannel channel)
    {
        if (_checking)
        {
            return;
        }
        _checking = true;
        Status = "Looking…";
        Checked?.Invoke();
        var result = await ReleaseFeed.CheckAsync(_http, _config, _feed, _stop.Token);
        _checking = false;
        if (_stop.IsCancellationRequested)
        {
            return;
        }
        _state.LastCheck = DateTimeOffset.Now;
        _state.PausedUntil = result.PausedUntil;
        if (result.Releases is { } releases)
        {
            // Only a release with a .deb: one without has nothing to install on Ubuntu.
            Available = Releases.Pick(releases, channel, Installed, r => r.Deb);
            _state.LatestVersion = Releases.Latest(releases, channel)?.VersionText ?? "";
            Status = Available is { } a ? $"IslandX {a.VersionText} is out." : $"IslandX {Releases.Text(Installed)} is the newest.";
        }
        else
        {
            Status = result.Error ?? "The check failed.";
            Console.Error.WriteLine($"IslandX: no update check ({Status})");
        }
        Status += $" Checked at {_state.LastCheck:t}.";
        bool tell = Available is { } found && _state.AnnouncedVersion != found.VersionText;
        if (tell)
        {
            _state.AnnouncedVersion = Available!.VersionText;
        }
        SafeFile.Write(StatePath, _state);
        Checked?.Invoke();
        if (tell)
        {
            Found?.Invoke(Available!);
        }
    }

    /// <summary>The release's page, with what is new and the .deb to download. Only GitHub's pages are opened.</summary>
    public void OpenPage(ReleaseInfo release) => Command.Open("xdg-open", Releases.IsTrustedUrl(release.PageUrl) ? release.PageUrl : _config.ReleasesPage);

    /// <summary>The browser downloads the .deb; double-click it to install.</summary>
    public void Download(ReleaseInfo release)
    {
        if (release.Deb is { } deb && Releases.IsTrustedUrl(deb.Url))
        {
            Command.Open("xdg-open", deb.Url);
        }
        else
        {
            OpenPage(release);
        }
    }

    /// <summary>Where updates come from: set in Directory.Build.props, as on Windows.</summary>
    static UpdateConfig ReadConfig()
    {
        var meta = Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value ?? "") ?? [];
        return new UpdateConfig(meta.GetValueOrDefault("IslandXGitHubOwner", ""), meta.GetValueOrDefault("IslandXGitHubRepo", ""));
    }

    public void Dispose()
    {
        _stop.Cancel();
        _http.Dispose();
    }
}
