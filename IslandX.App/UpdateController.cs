using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

public enum UpdateStage { Idle, Checking, UpToDate, Available, Downloading, Ready, Installing, Failed, Unsupported }

/// <summary>
/// Automatic updates from GitHub Releases. Checks 1 minute after startup and every 6 hours
/// (when allowed), downloads in the background, verifies, and installs through Windows'
/// MSIX deployment, which replaces the package atomically: if anything fails, the installed
/// version keeps running. Settings and data live outside the package and are never touched.
/// Nothing runs while idle except one timer that wakes every 6 hours.
/// </summary>
public sealed class UpdateController : IDisposable
{
    static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    static readonly TimeSpan Every = TimeSpan.FromHours(6);

    readonly IslandWindow _island;
    readonly Action _flushSettings;
    readonly Action<string> _log;
    readonly string _folder, _statePath, _downloads;
    readonly UpdateClient _client;
    readonly DispatcherTimer _timer = new();
    readonly DispatcherTimer _installRetry = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly CancellationTokenSource _cancel = new();
    IslandSettings _s;
    /// <summary>The update that is ready: a whole package downloaded here, or one Windows staged (the fast way).</summary>
    string? _packagePath, _stagedName, _readyVersion;
    /// <summary>Set when the fast way failed this session: the next attempt downloads the whole package.</summary>
    bool _fastFailed;

    public UpdateController(IslandWindow island, IslandSettings settings, string folder, Action flushSettings, Action<string> log)
    {
        (_island, _s, _folder, _flushSettings, _log) = (island, settings, folder, flushSettings, log);
        _statePath = Path.Combine(folder, "updates.json");
        _downloads = Path.Combine(folder, "updates");
        Config = ReadConfig();
        Installed = Releases.Normalize(AppPackage.CurrentVersion());
        State = LoadState();
        _client = new UpdateClient { ApiOverride = TestFeed() };

        var now = DateTimeOffset.Now;
        string running = Releases.Text(Installed);
        if (State.Pending is { Length: > 0 } pending && pending != running)
        {
            // Windows didn't finish replacing the package: the old version is still here, unharmed.
            State.Add(new UpdateHistoryEntry(now, pending, $"Didn't complete; {running} kept running"));
        }
        State.Pending = "";
        if (State.NoteRunning(running, now))
        {
            _island.ShowNotice("update", "IslandX updated", running, "");
        }
        SaveState();
        CleanDownloads(keep: null);

        if (!AppPackage.IsPackaged)
        {
            Stage = UpdateStage.Unsupported;
            Message = "Updates install into the installed app. This copy runs from a folder (a development build).";
        }
        else if (!Config.IsValid)
        {
            Stage = UpdateStage.Unsupported;
            Message = "No update source is configured in this build.";
        }
        _timer.Tick += (_, _) => OnTimer();
        _installRetry.Tick += (_, _) => TryAutoInstall();
        _timer.Interval = FirstCheck;
        _timer.Start();
    }

    public UpdateConfig Config { get; }
    public Version Installed { get; }
    public UpdateState State { get; }
    public UpdateStage Stage { get; private set; } = UpdateStage.Idle;
    public string? Message { get; private set; }
    public ReleaseInfo? Available { get; private set; }

    /// <summary>The channel's newest release seen at the last check (newer or not).</summary>
    public ReleaseInfo? Latest { get; private set; }
    public double Progress { get; private set; }

    public event Action? Changed;

    public bool CanCheck => Stage is not (UpdateStage.Unsupported or UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Installing);

    public void ApplySettings(IslandSettings settings)
    {
        bool channelChanged = settings.UpdateChannel != _s.UpdateChannel;
        _s = settings;
        if (channelChanged && Stage is UpdateStage.UpToDate or UpdateStage.Available)
        {
            _ = CheckAsync(manual: true); // Show what the other channel offers.
        }
    }

    void OnTimer()
    {
        _timer.Interval = Every;
        if (_s.UpdatesAutoCheck && !(State.PausedUntil > DateTimeOffset.UtcNow))
        {
            _ = CheckAsync(manual: false);
        }
    }

    /// <summary>Asks GitHub for the newest release of the chosen channel.</summary>
    public async Task CheckAsync(bool manual)
    {
        if (!CanCheck || (!manual && Stage == UpdateStage.Ready))
        {
            return;
        }
        Set(UpdateStage.Checking, null);
        var result = await _client.CheckAsync(Config, _cancel.Token);
        State.LastCheck = DateTimeOffset.Now;
        State.PausedUntil = result.PausedUntil;
        if (result.Releases is null)
        {
            SaveState();
            Set(UpdateStage.Failed, result.Error);
            _log($"Update check failed: {result.Error}");
            return;
        }
        Latest = Releases.Latest(result.Releases, _s.UpdateChannel);
        Available = Releases.Pick(result.Releases, _s.UpdateChannel, Installed);
        State.LatestVersion = Latest?.VersionText ?? "";
        SaveState();
        if (Available is null)
        {
            Set(UpdateStage.UpToDate, Latest is null ? "No releases published yet." : null);
            return;
        }
        if (_readyVersion == Available.VersionText && (_stagedName is not null || File.Exists(_packagePath)))
        {
            Set(UpdateStage.Ready, null); // Already downloaded and verified.
            return;
        }
        Set(UpdateStage.Available, null);
        if (State.AnnouncedVersion != Available.VersionText)
        {
            State.AnnouncedVersion = Available.VersionText;
            SaveState();
            _island.ShowNotice("update", "Update available", $"IslandX {Available.VersionText}", "");
        }
        if (_s.UpdatesAutoDownload)
        {
            await DownloadAsync();
        }
    }

    /// <summary>Downloads and verifies the available update.</summary>
    public async Task DownloadAsync()
    {
        if (Available is not { } release || Stage is UpdateStage.Downloading or UpdateStage.Installing)
        {
            return;
        }
        Progress = 0;
        Set(UpdateStage.Downloading, null);
        var progress = new Progress<double>(p =>
        {
            if (p - Progress >= 0.01 || p >= 1)
            {
                Progress = p;
                Changed?.Invoke();
            }
        });
        try
        {
            CleanDownloads(keep: null);
            (_packagePath, _stagedName, _readyVersion) = (null, null, null);
            if (!_fastFailed)
            {
                try
                {
                    _stagedName = await UpdateClient.StageAsync(release, progress, _cancel.Token);
                }
                catch (UpdateException e)
                {
                    // Windows couldn't fetch only the changes (older Windows, a network hiccup): get the whole file.
                    _fastFailed = true;
                    _log($"Fast update download failed, downloading the whole package: {e.Message}");
                    Progress = 0;
                    Changed?.Invoke();
                }
            }
            if (_stagedName is null)
            {
                _packagePath = await _client.DownloadAsync(release, _downloads, progress, _cancel.Token);
            }
            _readyVersion = release.VersionText;
            Set(UpdateStage.Ready, null);
            TryAutoInstall();
        }
        catch (UpdateException e)
        {
            (_packagePath, _stagedName, _readyVersion) = (null, null, null);
            State.Add(new UpdateHistoryEntry(DateTimeOffset.Now, release.VersionText, $"Download failed: {e.Message}"));
            SaveState();
            Set(UpdateStage.Failed, e.Message);
            _log($"Update download failed: {e.Message}");
        }
        catch (OperationCanceledException)
        {
            // IslandX is closing.
        }
    }

    void TryAutoInstall()
    {
        _installRetry.Stop();
        if (Stage != UpdateStage.Ready || !_s.UpdatesAutoInstall)
        {
            return;
        }
        if (_island.IsOpen)
        {
            _installRetry.Start(); // Not while the island is in use: try again in a minute.
            return;
        }
        _ = InstallAsync();
    }

    /// <summary>Installs the downloaded update; IslandX closes and restarts as the new version.</summary>
    public async Task InstallAsync()
    {
        if (Stage != UpdateStage.Ready || _packagePath is null && _stagedName is null || Available is not { } release)
        {
            return;
        }
        _installRetry.Stop();
        Set(UpdateStage.Installing, null);
        _flushSettings(); // The pending settings save happens now, before Windows closes IslandX.
        State.Pending = release.VersionText;
        SaveState();
        string? error = _stagedName is { } staged
            ? await UpdateClient.InstallStagedAsync(staged)
            : await UpdateClient.InstallAsync(_packagePath!);
        // Still running: Windows refused, or finished without closing IslandX.
        State.Pending = "";
        if (error is not null)
        {
            State.Add(new UpdateHistoryEntry(DateTimeOffset.Now, release.VersionText, $"Install failed: {error}"));
            SaveState();
            CleanDownloads(keep: null);
            _fastFailed |= _stagedName is not null; // Next time, the whole package.
            (_packagePath, _stagedName, _readyVersion) = (null, null, null);
            Set(UpdateStage.Failed, $"{error} IslandX {Releases.Text(Installed)} keeps running.");
            _log($"Update install failed: {error}");
        }
        else
        {
            SaveState();
            Set(UpdateStage.Ready, "Installed. It takes effect when IslandX restarts.");
        }
    }

    void Set(UpdateStage stage, string? message)
    {
        Stage = stage;
        Message = message;
        Changed?.Invoke();
    }

    static UpdateConfig ReadConfig()
    {
        var meta = Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value ?? "") ?? [];
        return new UpdateConfig(meta.GetValueOrDefault("IslandXGitHubOwner", ""), meta.GetValueOrDefault("IslandXGitHubRepo", ""));
    }

    /// <summary>
    /// For testing the whole update path without publishing: a file "update-test-feed.txt" in the
    /// settings folder naming a release list on this PC (http://127.0.0.1 or localhost only).
    /// </summary>
    string? TestFeed()
    {
        try
        {
            string path = Path.Combine(_folder, "update-test-feed.txt");
            if (File.Exists(path) && Uri.TryCreate(File.ReadAllText(path).Trim(), UriKind.Absolute, out var uri) && uri.IsLoopback)
            {
                _log($"Updates read from a local test feed: {uri}");
                return uri.ToString();
            }
        }
        catch (IOException)
        {
        }
        return null;
    }

    UpdateState LoadState()
    {
        try
        {
            if (File.Exists(_statePath))
            {
                return JsonSerializer.Deserialize<UpdateState>(File.ReadAllText(_statePath), IslandJson.Options) ?? new UpdateState();
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            _log($"updates.json unreadable, starting fresh: {e.Message}");
        }
        return new UpdateState();
    }

    void SaveState()
    {
        try
        {
            IslandJson.WriteFile(_statePath, State);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log($"Saving updates.json failed: {e.Message}");
        }
    }

    /// <summary>Removes downloaded packages (verified copies are re-downloaded when needed).</summary>
    void CleanDownloads(string? keep)
    {
        try
        {
            if (Directory.Exists(_downloads))
            {
                foreach (string file in Directory.GetFiles(_downloads))
                {
                    if (!string.Equals(file, keep, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(file);
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // In use or locked: removed next time.
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _installRetry.Stop();
        _cancel.Cancel();
        _client.Dispose();
        _cancel.Dispose();
    }
}
