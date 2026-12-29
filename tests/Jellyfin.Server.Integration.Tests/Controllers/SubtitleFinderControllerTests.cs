using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class SubtitleFinderControllerTests : IClassFixture<JellyfinApplicationFactory>
{
    private static readonly string _film = $"Videos/{Guid.NewGuid()}/Subtitles/";

    private readonly JellyfinApplicationFactory _factory;

    public SubtitleFinderControllerTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Outsider_GetsNothing()
    {
        var token = TestContext.Current.CancellationToken;
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("Subtitles/Languages", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(_film + "Search?language=es", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(_film + "Search/1", null, token)).StatusCode);

        client.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(client));
        Assert.Contains("NotConnected", await client.GetStringAsync("Subtitles/Languages", token), StringComparison.Ordinal);

        // A film somebody cannot see is the same as one that is not there
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(_film + "Search?language=es", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(_film + "Search/1", null, token)).StatusCode);
    }
}
