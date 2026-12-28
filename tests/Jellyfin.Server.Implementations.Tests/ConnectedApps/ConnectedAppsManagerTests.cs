using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.ConnectedApps;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.ConnectedApps;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ConnectedApps;

public class ConnectedAppsManagerTests
{
    [Theory]
    [InlineData("192.168.1.5:7878", "http://192.168.1.5:7878")]
    [InlineData(" http://nas:6767/ ", "http://nas:6767")]
    [InlineData("https://home.example/radarr/?x=1#top", "https://home.example/radarr")]
    [InlineData("ftp://nas", "")]
    [InlineData("not an address", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void NormalizeUrl_WhatPeoplePaste_BecomesAnAddress(string? typed, string expected)
        => Assert.Equal(expected, ConnectedAppsManager.NormalizeUrl(typed));

    [Theory]
    [InlineData(HttpStatusCode.OK, "{\"appName\":\"Sonarr\",\"version\":\"4\"}", ConnectedAppState.WrongApp)]
    [InlineData(HttpStatusCode.OK, "<html>a router</html>", ConnectedAppState.WrongApp)]
    [InlineData(HttpStatusCode.OK, "[]", ConnectedAppState.WrongApp)]
    [InlineData(HttpStatusCode.NotFound, "", ConnectedAppState.WrongApp)]
    [InlineData(HttpStatusCode.Unauthorized, "", ConnectedAppState.WrongKey)]
    [InlineData(HttpStatusCode.InternalServerError, "", ConnectedAppState.Error)]
    [InlineData(null, "", ConnectedAppState.Unreachable)]
    public async Task CheckAsync_SomethingWrong_SaysWhat(HttpStatusCode? code, string body, ConnectedAppState expected)
    {
        var manager = Create(_ => code is null ? throw new HttpRequestException() : (code.Value, body));
        var result = await manager.CheckAsync(ConnectedAppKind.Radarr, "nas:7878", "key", CancellationToken.None);
        Assert.Equal(expected, result.State);
    }

    [Fact]
    public async Task CheckAsync_RightApp_ReturnsTheChoices()
    {
        var manager = Create(path => (HttpStatusCode.OK, path switch
        {
            "/api/v3/system/status" => "{\"appName\":\"Radarr\",\"version\":\"7.1\"}",
            "/api/v3/qualityprofile" => "[{\"id\":4,\"name\":\"HD-1080p\"}]",
            _ => "[{\"path\":\"/films\"}]"
        }));

        var result = await manager.CheckAsync(ConnectedAppKind.Radarr, "nas:7878", "key", CancellationToken.None);

        Assert.Equal(ConnectedAppState.Connected, result.State);
        Assert.Equal("7.1", result.Version);
        Assert.Equal([new ConnectedAppProfile(4, "HD-1080p")], result.QualityProfiles);
        Assert.Equal(["/films"], result.RootFolders);
    }

    private static ConnectedAppsManager Create(Func<string, (HttpStatusCode Code, string Body)> answer)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(i => i.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new Handler(answer)));
        return new ConnectedAppsManager(Mock.Of<IConfigurationManager>(), factory.Object);
    }

    private sealed class Handler(Func<string, (HttpStatusCode Code, string Body)> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (code, body) = answer(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8) });
        }
    }
}
