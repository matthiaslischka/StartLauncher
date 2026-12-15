using System.Net;
using StartLauncher.Core.Settings;
using StartLauncher.Core.Updates;

namespace StartLauncher.Core.Tests;

public class UpdateCheckerTests
{
    [Theory]
    [InlineData("2.1.0", "2.0.0", true)]
    [InlineData("v2.1.0", "2.0.0", true)]
    [InlineData("2.0.1", "2.0.0", true)]
    [InlineData("10.0.0", "9.9.9", true)]
    [InlineData("2.0.0", "2.0.0", false)]
    [InlineData("2.0", "2.0.0", false)]
    [InlineData("1.9.9", "2.0.0", false)]
    [InlineData("2.0.0", "2.0.0-ci.17", true)]       // a release beats a CI build of the same version
    [InlineData("2.0.0-beta.1", "2.0.0", false)]
    [InlineData("2.1.0", "2.0.0+abc123", true)]      // build metadata is ignored
    [InlineData("1.0.136", "2.0.0", false)]          // old tags of the previous app
    [InlineData("nonsense", "2.0.0", false)]
    [InlineData("2.1.0", "nonsense", false)]
    public void IsNewer(string candidate, string current, bool expected)
        => Assert.Equal(expected, UpdateChecker.IsNewer(candidate, current));

    private const string Release = """{ "tag_name": "v2.1.0", "html_url": "https://github.com/matthiaslischka/StartLauncher/releases/tag/v2.1.0", "draft": false, "prerelease": false }""";

    [Fact]
    public void FromJson_returns_newer_release()
    {
        var u = UpdateChecker.FromJson(Release, "2.0.0");
        Assert.NotNull(u);
        Assert.Equal("2.1.0", u!.Version);
        Assert.Equal("https://github.com/matthiaslischka/StartLauncher/releases/tag/v2.1.0", u.Url);
    }

    [Theory]
    [InlineData("2.1.0")]                                                    // same version
    [InlineData("3.0.0")]                                                    // running a newer one
    public void FromJson_returns_null_when_not_newer(string current)
        => Assert.Null(UpdateChecker.FromJson(Release, current));

    [Theory]
    [InlineData("""{ "tag_name": "v2.1.0", "html_url": "https://x.example/r", "prerelease": true }""")]
    [InlineData("""{ "tag_name": "v2.1.0", "html_url": "https://x.example/r", "draft": true }""")]
    [InlineData("""{ "tag_name": "v2.1.0", "html_url": "http://x.example/r" }""")]          // not https
    [InlineData("""{ "tag_name": "v2.1.0" }""")]
    [InlineData("""{ "message": "API rate limit exceeded" }""")]
    [InlineData("""[]""")]
    [InlineData("""not json""")]
    public void FromJson_ignores_unusable_responses(string json)
        => Assert.Null(UpdateChecker.FromJson(json, "2.0.0"));

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            return Task.FromResult(respond(request));
        }
    }

    [Fact]
    public async Task CheckAsync_queries_the_latest_release_with_a_user_agent()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release) });
        var u = await new UpdateChecker(new HttpClient(handler)).CheckAsync("2.0.0");

        Assert.Equal("2.1.0", u?.Version);
        Assert.Equal(UpdateChecker.LatestReleaseApi, handler.Last!.RequestUri!.ToString());
        Assert.Contains("STARTLAUNCHER/2.0.0", handler.Last.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task CheckAsync_returns_null_on_http_errors_and_when_offline()
    {
        var forbidden = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        Assert.Null(await new UpdateChecker(new HttpClient(forbidden)).CheckAsync("2.0.0"));

        var offline = new FakeHandler(_ => throw new HttpRequestException("No such host is known."));
        Assert.Null(await new UpdateChecker(new HttpClient(offline)).CheckAsync("2.0.0"));
    }

    [Fact]
    public void Settings_without_the_field_keep_the_check_on()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path, t.Combine("sm"));
        Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFile)!);
        File.WriteAllText(paths.SettingsFile, """{ "schemaVersion": 1, "theme": "dark" }""");

        var store = new SettingsStore(paths);
        Assert.True(store.Load().CheckForUpdates);

        store.Save(store.Load() with { CheckForUpdates = false });
        Assert.False(store.Load().CheckForUpdates);
    }
}
