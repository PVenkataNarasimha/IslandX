using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;
using IslandX.Core;
using Windows.Management.Deployment;

namespace IslandX.Services;

/// <summary>A check, download or install that failed; the message is shown to the user.</summary>
public sealed class UpdateException(string message) : Exception(message);

/// <summary>Result of asking GitHub for releases. <see cref="PausedUntil"/> is set when GitHub's rate limit was hit.</summary>
public sealed record UpdateCheck(List<ReleaseInfo>? Releases, string? Error, DateTimeOffset? PausedUntil);

/// <summary>
/// Talks to GitHub Releases over HTTPS and installs MSIX packages with Windows' own
/// deployment API. Nothing is executed from the download: Windows installs the package
/// only if its signature is trusted and its identity matches the installed IslandX.
/// No account, token or personal data is sent; the user agent is generic.
/// </summary>
public sealed class UpdateClient : IDisposable
{
    readonly HttpClient _http;

    public UpdateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("IslandX-Updater", "1"));
    }

    /// <summary>Overrides the release list URL (tests only: a local copy of GitHub's API). Must still be HTTPS or localhost.</summary>
    public string? ApiOverride { get; init; }

    public async Task<UpdateCheck> CheckAsync(UpdateConfig config, CancellationToken cancel)
    {
        if (!config.IsValid)
        {
            return new(null, "The update source isn't configured.", null);
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiOverride ?? config.ReleasesApi);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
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
            return new(Releases.Parse(json, allowLoopback: ApiOverride is not null), null, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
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
    /// Downloads the release's package into <paramref name="folder"/> and verifies it: size,
    /// SHA-256 (from the release's checksum file and GitHub's own digest, which must agree), and
    /// the package identity (name, publisher and version) against the installed app. Returns its path.
    /// </summary>
    public async Task<string> DownloadAsync(ReleaseInfo release, string folder, IProgress<double> progress, CancellationToken cancel)
    {
        var package = release.Package ?? throw new UpdateException("The release has no IslandX package.");
        string? expected = package.Sha256;
        if (release.Checksum is { } sumAsset)
        {
            string text = await GetSmallTextAsync(sumAsset.Url, cancel);
            string sum = Releases.ParseSha256(text) ?? throw new UpdateException("The release's checksum file is unreadable.");
            if (expected is not null && expected != sum)
            {
                throw new UpdateException("The release's checksum file and GitHub disagree about the package. Not installed.");
            }
            expected = sum;
        }
        if (expected is null)
        {
            throw new UpdateException("The release has no checksum, so the download can't be verified. Not installed.");
        }

        Directory.CreateDirectory(folder);
        string final = Path.Combine(folder, $"IslandX-{release.VersionText}.msix");
        string partial = final + ".partial";
        try
        {
            using (var response = await _http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                CheckFinalHost(response);
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? package.Size;
                if (total > Releases.MaxPackageBytes)
                {
                    throw new UpdateException("The package is larger than expected. Not installed.");
                }
                await using var source = await response.Content.ReadAsStreamAsync(cancel);
                await using var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancel)) > 0)
                {
                    done += read;
                    if (done > Releases.MaxPackageBytes)
                    {
                        throw new UpdateException("The package is larger than expected. Not installed.");
                    }
                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancel);
                    if (total > 0)
                    {
                        progress.Report(Math.Min(1, (double)done / total));
                    }
                }
                string actual = Convert.ToHexStringLower(sha.GetHashAndReset());
                if (actual != expected)
                {
                    throw new UpdateException("The download doesn't match the release's checksum (damaged or altered). It was deleted.");
                }
            }
            CheckIdentity(partial, release.Version);
            File.Move(partial, final, overwrite: true);
            return final;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException)
        {
            throw new UpdateException($"Download failed: {e.Message}");
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }
    }

    async Task<string> GetSmallTextAsync(string url, CancellationToken cancel)
    {
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
            CheckFinalHost(response);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > 4096)
            {
                throw new UpdateException("The release's checksum file is unexpectedly large.");
            }
            return await response.Content.ReadAsStringAsync(cancel);
        }
        catch (HttpRequestException e)
        {
            throw new UpdateException($"Couldn't read the release's checksum: {e.Message}");
        }
    }

    /// <summary>Redirects must stay on GitHub's HTTPS hosts.</summary>
    void CheckFinalHost(HttpResponseMessage response)
    {
        var uri = response.RequestMessage?.RequestUri;
        if (ApiOverride is null && (uri is null || uri.Scheme != Uri.UriSchemeHttps || !Releases.IsTrustedHost(uri.Host)))
        {
            throw new UpdateException("The download was redirected away from GitHub. Not installed.");
        }
    }

    /// <summary>The package must be IslandX, from the same publisher, at the release's version.</summary>
    static void CheckIdentity(string msix, Version version)
    {
        using var zip = ZipFile.OpenRead(msix);
        var entry = zip.GetEntry("AppxManifest.xml") ?? throw new UpdateException("The download isn't an MSIX package.");
        if (entry.Length > 1_000_000)
        {
            throw new UpdateException("The package manifest is unexpectedly large.");
        }
        XDocument manifest;
        using (var stream = entry.Open())
        {
            manifest = XDocument.Load(stream);
        }
        var identity = manifest.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Identity")
            ?? throw new UpdateException("The package has no identity.");
        string name = (string?)identity.Attribute("Name") ?? "";
        string publisher = (string?)identity.Attribute("Publisher") ?? "";
        bool versionOk = Version.TryParse((string?)identity.Attribute("Version"), out var v) && Releases.Normalize(v) == version;
        var current = AppPackage.Identity();
        if (current is null || name != current.Value.Name || publisher != current.Value.Publisher || !versionOk)
        {
            throw new UpdateException("The package isn't this IslandX (name, publisher or version differs). Not installed.");
        }
    }

    /// <summary>
    /// The fast download. Every MSIX carries a signed map of its 64 KB blocks, so Windows fetches only the
    /// blocks the installed version doesn't have (usually a few MB, since the .NET runtime rarely changes)
    /// and keeps the package in its own store, not yet installed ("staged"). Windows checks each block
    /// against the signed map and accepts the package only if its signature is trusted.
    /// Returns the full name to install: the installed identity at the release's version, so a package
    /// with any other name or publisher is never installed even if a download link pointed to one.
    /// </summary>
    public static async Task<string> StageAsync(ReleaseInfo release, IProgress<double> progress, CancellationToken cancel)
    {
        var package = release.Package ?? throw new UpdateException("The release has no IslandX package.");
        string fullName = AppPackage.FullName() is { } installed ? Releases.UpdateFullName(installed, release.Version) ?? "" : "";
        if (fullName.Length == 0)
        {
            throw new UpdateException("The installed package's identity couldn't be read.");
        }
        try
        {
            var result = await new PackageManager()
                .StagePackageByUriAsync(new Uri(package.Url), new StagePackageOptions())
                .AsTask(cancel, new Progress<DeploymentProgress>(p => progress.Report(Math.Min(1, p.percentage / 100.0))));
            if (result.ExtendedErrorCode is { HResult: not 0 } error)
            {
                throw new UpdateException($"{result.ErrorText} (0x{error.HResult:X8})");
            }
            return fullName;
        }
        catch (Exception e) when (e is not (OperationCanceledException or UpdateException))
        {
            // A failed deployment surfaces as an exception carrying its HRESULT. The caller falls back to the whole file.
            throw new UpdateException($"{e.Message} (0x{e.HResult:X8})");
        }
    }

    /// <summary>Installs a package <see cref="StageAsync"/> fetched; otherwise like <see cref="InstallAsync"/>.</summary>
    public static Task<string?> InstallStagedAsync(string fullName) =>
        DeployAsync(() => new PackageManager().RegisterPackageByFullNameAsync(fullName, null, DeploymentOptions.ForceApplicationShutdown));

    /// <summary>
    /// Installs a verified package over the running app. Windows closes IslandX to replace it and,
    /// because IslandX registers for restart first, starts the new version. Settings live outside the
    /// package (%LOCALAPPDATA%\IslandX), so they are untouched. If Windows refuses, the installed
    /// version keeps running unchanged and the reason is returned.
    /// </summary>
    public static Task<string?> InstallAsync(string msix) =>
        DeployAsync(() => new PackageManager().AddPackageAsync(new Uri(msix), null, DeploymentOptions.ForceApplicationShutdown));

    static async Task<string?> DeployAsync(Func<Windows.Foundation.IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress>> deploy)
    {
        RegisterApplicationRestart("--updated", 0);
        try
        {
            var result = await deploy();
            return result.IsRegistered || result.ExtendedErrorCode is null ? null : $"{result.ErrorText} (0x{result.ExtendedErrorCode.HResult:X8})";
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException)
        {
            return $"Windows refused the update: {e.Message}";
        }
        finally
        {
            UnregisterApplicationRestart(); // Still running: the update didn't happen.
        }
    }

    public void Dispose() => _http.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterApplicationRestart(string commandLine, int flags);

    [DllImport("kernel32.dll")]
    static extern int UnregisterApplicationRestart();
}
