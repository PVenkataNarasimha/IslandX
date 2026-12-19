using System.Net;
using IslandX.Core;

namespace IslandX.Tests;

public sealed class ReleaseFeedTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("islandx-feed-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    static readonly UpdateConfig Config = new("o", "r");

    static string Release(string tag, bool pre, params string[] names) =>
        "{" + $"\"tag_name\": \"{tag}\", \"prerelease\": {(pre ? "true" : "false")}, \"html_url\": \"https://github.com/o/r/releases/tag/{tag}\", \"assets\": ["
        + string.Join(",", names.Select(n => $"{{\"name\": \"{n}\", \"size\": 80000000, \"browser_download_url\": \"https://github.com/o/r/releases/download/{tag}/{n}\"}}")) + "]}";

    [Fact]
    public void Ubuntu_is_offered_only_a_release_with_a_deb()
    {
        var all = Releases.Parse($"[{Release("v0.22.0", true, "islandx_0.22.0_amd64.deb")},{Release("v0.21.1", false, "IslandX-0.21.1.msix")},"
            + $"{Release("v0.21.0", false, "IslandX-0.21.0.msix", "islandx_0.21.0_amd64.deb")},{Release("v0.20.0", false, "islandx_0.20.0_amd64.deb")}]");
        var installed = new Version(0, 20, 1);
        Assert.Equal("0.21.0", Releases.Pick(all, UpdateChannel.Stable, installed, r => r.Deb)?.VersionText);
        Assert.Equal("0.22.0", Releases.Pick(all, UpdateChannel.Preview, installed, r => r.Deb)?.VersionText);
        Assert.Equal("0.21.1", Releases.Pick(all, UpdateChannel.Stable, installed)?.VersionText); // Windows: its own package.
        Assert.Null(Releases.Pick(all, UpdateChannel.Stable, new Version(0, 21, 0), r => r.Deb));
        Assert.Equal("https://github.com/o/r/releases/download/v0.21.0/islandx_0.21.0_amd64.deb", all[2].Deb?.Url);
    }

    sealed class Answer(HttpStatusCode code, string body, Action<HttpResponseMessage>? headers = null) : HttpMessageHandler
    {
        public HttpRequestMessage? Asked;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked = request;
            var response = new HttpResponseMessage(code) { Content = new StringContent(body), RequestMessage = request };
            headers?.Invoke(response);
            return Task.FromResult(response);
        }
    }

    static async Task<(UpdateCheck Result, HttpRequestMessage? Asked)> Check(Answer answer, string? feed = null)
    {
        using var http = ReleaseFeed.NewClient(answer, TimeSpan.FromSeconds(5));
        return (await ReleaseFeed.CheckAsync(http, Config, feed, CancellationToken.None), answer.Asked);
    }

    [Fact]
    public async Task Asks_GitHub_without_naming_anyone()
    {
        var (result, asked) = await Check(new(HttpStatusCode.OK, $"[{Release("v1.0.0", false)}]"));
        Assert.Equal("1.0.0", Assert.Single(result.Releases!).VersionText);
        Assert.Equal(Config.ReleasesApi, asked!.RequestUri!.ToString());
        Assert.Equal("IslandX-Updater/1", asked.Headers.UserAgent.ToString());
        Assert.Null(asked.Headers.Authorization);
    }

    [Fact]
    public async Task Says_why_it_failed()
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(30);
        var limited = await Check(new(HttpStatusCode.Forbidden, "", r =>
        {
            r.Headers.Add("x-ratelimit-remaining", "0");
            r.Headers.Add("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString());
        }));
        Assert.Null(limited.Result.Releases);
        Assert.Equal(reset.ToUnixTimeSeconds(), limited.Result.PausedUntil?.ToUnixTimeSeconds());
        Assert.Contains("No releases", (await Check(new(HttpStatusCode.NotFound, ""))).Result.Error);
        Assert.Contains("500", (await Check(new(HttpStatusCode.InternalServerError, ""))).Result.Error);
        Assert.NotNull((await Check(new(HttpStatusCode.OK, "{not json"))).Result.Error);
        Assert.Contains("configured", (await ReleaseFeed.CheckAsync(new HttpClient(), new UpdateConfig("", "r"), null, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task A_test_feed_is_on_this_PC_only()
    {
        Assert.Null(ReleaseFeed.TestFeed(_folder));
        File.WriteAllText(Path.Combine(_folder, "update-test-feed.txt"), "https://example.com/releases\n");
        Assert.Null(ReleaseFeed.TestFeed(_folder));
        File.WriteAllText(Path.Combine(_folder, "update-test-feed.txt"), "http://127.0.0.1:8123/releases\n");
        string feed = ReleaseFeed.TestFeed(_folder)!;
        Assert.Equal("http://127.0.0.1:8123/releases", feed);
        var (_, asked) = await Check(new(HttpStatusCode.OK, "[]"), feed);
        Assert.Equal(feed, asked!.RequestUri!.ToString());
    }
}
