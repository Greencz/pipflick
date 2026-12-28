using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class ConnectedAppsControllerTests : IClassFixture<JellyfinApplicationFactory>
{
    private const string Key = "a-secret-key";

    private readonly JellyfinApplicationFactory _factory;

    public ConnectedAppsControllerTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SavedKey_IsNeverHandedOut()
    {
        var token = TestContext.Current.CancellationToken;
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("ConnectedApps", token)).StatusCode);

        client.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(client));
        var app = new { Url = "nas:6767/", ApiKey = Key };
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("ConnectedApps", new { Bazarr = app }, token)).StatusCode);

        // Saving again without the key keeps it
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("ConnectedApps", new { Bazarr = new { Url = "nas:6768" } }, token)).StatusCode);
        var saved = await client.GetStringAsync("ConnectedApps", token);
        Assert.Contains("\"Url\":\"http://nas:6768\",\"HasApiKey\":true", saved, System.StringComparison.Ordinal);
        Assert.DoesNotContain(Key, saved, System.StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("System/Configuration/connectedapps", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("System/Configuration/ConnectedApps", token)).StatusCode);
    }
}
