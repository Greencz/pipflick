using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.ConnectedApps;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ConnectedApps;

/// <summary>
/// What an administrator hears when an address or a key is not right.
/// </summary>
public class ConnectedAppProbeTests
{
    private const string Radarr = "{\"appName\":\"Radarr\",\"version\":\"6.0.4\"}";
    private const string OldBazarr = "{\"data\":{\"bazarr_version\":\"1.4.0\"}}";

    private readonly List<(string Url, bool HasKey)> _asked = [];
    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = [];

    private Func<HttpResponseMessage> _otherwise = () => Text(HttpStatusCode.NotFound, "nothing");

    [Fact]
    public async Task WorkingApp_IsFinished()
    {
        AddRadarr("http://nas:7878");
        var check = await RunAsync("http://nas:7878");
        Assert.Equal((ConnectedAppState.Connected, "6.0.4", null), (check.State, check.Version, check.BetterUrl));
        Assert.Empty(check.Problems);
        Assert.All(_asked, i => Assert.DoesNotContain("the-key", i.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AppWithoutAnything_SaysAllThatIsMissing()
    {
        AddRadarr("http://nas:7878");
        foreach (var list in new[] { "qualityprofile", "rootfolder", "indexer", "downloadclient" })
        {
            Answer("http://nas:7878/api/v3/" + list, "[]");
        }

        Assert.Equal(
            [ConnectedAppProblem.NoFolder, ConnectedAppProblem.NoQuality, ConnectedAppProblem.NoIndexer, ConnectedAppProblem.NoDownloader],
            (await RunAsync("http://nas:7878")).Problems);
    }

    [Fact]
    public async Task WhatTheAppKnowsAboutOthers_IsLookedAtAgainFirst()
    {
        AddRadarr("http://nas:7878");
        Answer("http://nas:7878/api/v3/health", "[{\"source\":\"DownloadClientCheck\",\"type\":\"error\"},{\"source\":\"IndexerStatusCheck\",\"type\":\"warning\"},{\"source\":\"RemotePathMappingCheck\",\"type\":\"warning\"}]");
        Answer("http://nas:7878/api/v3/rootfolder", "[{\"path\":\"/films\",\"accessible\":false}]");
        Assert.Equal(
            [ConnectedAppProblem.FolderNotOpen, ConnectedAppProblem.DownloaderNotAnswering, ConnectedAppProblem.DownloadsNotVisible],
            (await RunAsync("http://nas:7878")).Problems);

        // By now the download program is back
        _answers["http://nas:7878/api/v3/command"] = () =>
        {
            Answer("http://nas:7878/api/v3/health", "[]");
            return Text(HttpStatusCode.Created, "{\"id\":1,\"status\":\"completed\"}");
        };
        Assert.Equal([ConnectedAppProblem.FolderNotOpen], (await RunAsync("http://nas:7878")).Problems);
    }

    [Theory]
    [InlineData("<title>Sonarr</title>", "Sonarr")]
    [InlineData("<title>Login - Prowlarr</title>", "Prowlarr")]
    [InlineData("<title>My <b>secret</b> page</title>", null)]
    [InlineData("<title>secret router</title>", null)]
    public async Task OtherApp_IsNamedOnlyIfItIsWellKnown(string page, string? expected)
    {
        Answer("http://nas:8989/login", page);
        var check = await RunAsync("http://nas:8989");
        Assert.Equal((ConnectedAppState.WrongApp, expected), (check.State, check.FoundApp));
    }

    [Theory]
    [InlineData("Sonarr", ConnectedAppState.WrongApp, "Sonarr")]
    [InlineData("Radarr", ConnectedAppState.WrongKey, null)]
    [InlineData("", ConnectedAppState.WrongKey, null)]
    public async Task RefusedKey_IsOnlyAWrongKeyAtTheRightApp(string title, ConnectedAppState expected, string? found)
    {
        Answer("http://nas:1/api/v3/system/status", "Unauthorized", HttpStatusCode.Unauthorized);
        Answer("http://nas:1/login", "<title>" + title + "</title>");
        var check = await RunAsync("http://nas:1");
        Assert.Equal((expected, found), (check.State, check.FoundApp));

        // Who asks for the name of a stranger does not hand over the key
        Assert.All(_asked.Where(i => !i.Url.Contains("/api/", StringComparison.Ordinal)), i => Assert.False(i.HasKey));
    }

    [Fact]
    public async Task ForgottenFolder_IsFound()
    {
        AddRadarr("https://home.example/radarr");
        var check = await RunAsync("https://home.example");
        Assert.Equal((ConnectedAppState.Connected, "https://home.example/radarr"), (check.State, check.BetterUrl));
    }

    [Fact]
    public async Task FolderTooMuch_IsLeftOut()
    {
        AddRadarr("http://nas:7878");
        _otherwise = () => Text(HttpStatusCode.OK, "<html><title>Radarr</title></html>");
        var check = await RunAsync("http://nas:7878/movies");
        Assert.Equal((ConnectedAppState.Connected, "http://nas:7878"), (check.State, check.BetterUrl));
    }

    [Fact]
    public async Task RedirectOnTheSameComputer_IsFollowed()
    {
        AddRadarr("http://nas:7878/radarr");
        Redirect("http://nas:7878/api/v3/system/status", "/radarr/api/v3/system/status");
        Assert.Equal((ConnectedAppState.Connected, "http://nas:7878/radarr"), Pick(await RunAsync("http://nas:7878")));

        AddRadarr("https://nas");
        Redirect("http://nas/api/v3/system/status", "https://nas/api/v3/system/status");
        Assert.Equal((ConnectedAppState.Connected, "https://nas"), Pick(await RunAsync("http://nas")));
    }

    [Theory]
    [InlineData("https://evil.example/api/v3/system/status")]
    [InlineData("http://home.example/api/v3/system/status")]
    [InlineData("https://home.example/login?next=/")]
    [InlineData("https://home.example/api/v3/system/status")]
    [InlineData("file:///api/v3/system/status")]
    [InlineData(null)]
    public async Task OtherRedirects_AreNotFollowed(string? to)
    {
        Redirect("https://home.example/api/v3/system/status", to);
        Assert.Equal(ConnectedAppState.SentElsewhere, (await RunAsync("https://home.example")).State);

        // Three times at most, also when it only runs in a circle
        Assert.All(_asked, i => Assert.StartsWith("https://home.example/", i.Url, StringComparison.Ordinal));
        Assert.InRange(_asked.Count, 1, 4);
    }

    [Fact]
    public async Task NoHttps_IsOfferedWithoutSendingTheKeyInPlain()
    {
        Fail("https://nas:7878", HttpRequestError.SecureConnectionError);
        Answer("http://nas:7878/ping", "{\"status\":\"OK\"}");
        Assert.Equal((ConnectedAppState.NoHttps, "http://nas:7878"), Pick(await RunAsync("https://nas:7878")));
        Assert.All(_asked.Where(i => i.Url.StartsWith("http:", StringComparison.Ordinal)), i => Assert.False(i.HasKey));
    }

    [Fact]
    public async Task BadCertificate_IsCalledThat()
    {
        var inner = new ConnectedAppException(ConnectedAppState.BadCertificate, "Not valid");
        _answers["https://nas:9898"] = () => throw new HttpRequestException(HttpRequestError.SecureConnectionError, inner: inner);
        Assert.Equal((ConnectedAppState.BadCertificate, null), Pick(await RunAsync("https://nas:9898")));

        // Also when it was typed without the s
        Answer("http://nas:9898/api/v3/system/status", "The plain HTTP request was sent to HTTPS port", HttpStatusCode.BadRequest);
        Assert.Equal((ConnectedAppState.BadCertificate, "https://nas:9898"), Pick(await RunAsync("http://nas:9898")));
    }

    [Fact]
    public async Task AppThatHangsUp_HasNoCertificateProblem()
    {
        Fail("http://nas:7878", HttpRequestError.ResponseEnded);
        Fail("https://nas:7878", HttpRequestError.SecureConnectionError);
        Assert.Equal(ConnectedAppState.Unreachable, (await RunAsync("http://nas:7878")).State);
        Assert.Equal(ConnectedAppState.Unreachable, (await RunAsync("https://nas:7878")).State);
    }

    [Fact]
    public async Task OnlyHttps_IsUsed()
    {
        AddRadarr("https://nas:9898");
        Answer("http://nas:9898/api/v3/system/status", "The plain HTTP request was sent to HTTPS port", HttpStatusCode.BadRequest);
        Assert.Equal((ConnectedAppState.Connected, "https://nas:9898"), Pick(await RunAsync("http://nas:9898")));

        Fail("http://nas:9898", HttpRequestError.ResponseEnded);
        _answers.Remove("http://nas:9898/api/v3/system/status");
        Assert.Equal((ConnectedAppState.Connected, "https://nas:9898"), Pick(await RunAsync("http://nas:9898")));
    }

    [Fact]
    public async Task OldOnes_AreTooOld()
    {
        Answer("http://nas:7878/api/v3/system/status", "{\"appName\":\"Radarr\",\"version\":\"3.2.2\"}");
        Assert.Equal((ConnectedAppState.TooOld, "3.2.2"), Pick2(await RunAsync("http://nas:7878")));

        _answers.Clear();
        _otherwise = () => Text(HttpStatusCode.OK, "<title>Sonarr</title>");
        Answer("http://nas:8989/api/system/status", "{\"version\":\"2.0.0\"}");
        Assert.Equal((ConnectedAppState.TooOld, "2.0.0"), Pick2(await RunAsync("http://nas:8989", ConnectedAppKind.Sonarr)));

        // An old Bazarr shows its page instead of its jobs
        _otherwise = () => Text(HttpStatusCode.OK, "<title>Bazarr</title>");
        Answer("http://nas:6767/api/system/status", OldBazarr);
        Assert.Equal((ConnectedAppState.TooOld, "1.4.0"), Pick2(await RunAsync("http://nas:6767", ConnectedAppKind.Bazarr)));
    }

    [Fact]
    public async Task Bazarr_SaysItsLanguagesAndWhatIsMissing_AndNoneOfItsSecrets()
    {
        Answer("http://nas:6767/api/system/status", "{\"data\":{\"bazarr_version\":\"1.6.3\"}}");
        Answer("http://nas:6767/api/system/jobs", "{\"data\":[]}");
        Answer("http://nas:6767/api/system/languages/profiles", "[{\"profileId\":2,\"name\":\"Czech\",\"items\":[{\"language\":\"cs\"},{\"language\":\"en\"},{\"language\":\"cs\"}]}]");
        Answer("http://nas:6767/api/system/settings", "{\"general\":{\"enabled_providers\":[],\"use_radarr\":false,\"use_sonarr\":true},\"auth\":{\"apikey\":\"hidden\"}}");
        var check = await RunAsync("http://nas:6767", ConnectedAppKind.Bazarr);
        Assert.Equal([ConnectedAppProblem.NoSubtitleSources, ConnectedAppProblem.BazarrWithoutRadarr], check.Problems);
        var languages = Assert.Single(check.LanguageProfiles!);
        Assert.Equal((2, "Czech"), (languages.Id, languages.Name));
        Assert.Equal(["cs", "en"], languages.Languages);
        Assert.DoesNotContain("hidden", System.Text.Json.JsonSerializer.Serialize(check), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://nas:7878", HttpRequestError.NameResolutionError, ConnectedAppState.UnknownName)]
    [InlineData("http://nas:7878", HttpRequestError.ConnectionError, ConnectedAppState.Unreachable)]
    [InlineData("http://localhost:7878", HttpRequestError.ConnectionError, ConnectedAppState.OwnContainer)]
    [InlineData("http://127.0.0.1:7878", HttpRequestError.ConnectionError, ConnectedAppState.OwnContainer)]
    public async Task NoAnswer_SaysWhy(string url, HttpRequestError error, ConnectedAppState expected)
    {
        Fail(url, error);
        Assert.Equal(expected, (await RunAsync(url)).State);
    }

    [Fact]
    public async Task HugeAnswer_IsNotRead()
    {
        _otherwise = () => new HttpResponseMessage { Content = new ByteArrayContent(new byte[ConnectedAppClient.SmallAnswer + 1]) };
        Assert.Equal(ConnectedAppState.WrongApp, (await RunAsync("http://nas:7878")).State);
    }

    [Fact]
    public async Task SlowAnswer_IsNotWaitedFor()
    {
        var ex = await Assert.ThrowsAsync<ConnectedAppException>(() => CreateClient(isSlow: true)
            .SendAsync(HttpMethod.Get, "http://nas", "/", null, null, TimeSpan.FromMilliseconds(30), 100, CancellationToken.None));
        Assert.Equal(ConnectedAppState.TooSlow, ex.State);
    }

    private static HttpResponseMessage Text(HttpStatusCode code, string text) => new(code) { Content = new StringContent(text, Encoding.UTF8) };

    private static (ConnectedAppState State, string? BetterUrl) Pick(ConnectedAppCheck check) => (check.State, check.BetterUrl);

    private static (ConnectedAppState State, string? Version) Pick2(ConnectedAppCheck check) => (check.State, check.Version);

    private void Answer(string url, string text, HttpStatusCode code = HttpStatusCode.OK) => _answers[url] = () => Text(code, text);

    private void Fail(string url, HttpRequestError error) => _answers[url] = () => throw new HttpRequestException(error, inner: error == HttpRequestError.SecureConnectionError ? new AuthenticationException() : null);

    private void Redirect(string url, string? to) => _answers[url] = () =>
    {
        var response = new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.Location = to is null ? null : new Uri(to, UriKind.RelativeOrAbsolute);
        return response;
    };

    private void AddRadarr(string url)
    {
        Answer(url + "/api/v3/system/status", Radarr);
        Answer(url + "/api/v3/qualityprofile", "[{\"id\":4,\"name\":\"HD-1080p\"}]");
        Answer(url + "/api/v3/rootfolder", "[{\"path\":\"/films\",\"accessible\":true}]");
        Answer(url + "/api/v3/indexer", "[{\"enableAutomaticSearch\":true}]");
        Answer(url + "/api/v3/downloadclient", "[{\"enable\":true}]");
        Answer(url + "/api/v3/health", "[]");
    }

    private Task<ConnectedAppCheck> RunAsync(string url, ConnectedAppKind kind = ConnectedAppKind.Radarr)
        => new ConnectedAppProbe(CreateClient()).RunAsync(kind, url, "the-key", TestContext.Current.CancellationToken);

    private ConnectedAppClient CreateClient(bool isSlow = false)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(i => i.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new Handler(this, isSlow)));
        return new ConnectedAppClient(factory.Object, isInContainer: true);
    }

    private sealed class Handler(ConnectedAppProbeTests test, bool isSlow) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (isSlow)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            var url = request.RequestUri!.AbsoluteUri;
            lock (test._asked)
            {
                test._asked.Add((url, request.Headers.Contains("X-Api-Key")));
            }

            return (test._answers.GetValueOrDefault(url) ?? test._answers.GetValueOrDefault(request.RequestUri.GetLeftPart(UriPartial.Authority)) ?? test._otherwise)();
        }
    }
}
