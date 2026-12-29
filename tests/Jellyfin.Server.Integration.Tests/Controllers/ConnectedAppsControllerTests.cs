using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class ConnectedAppsControllerTests : IClassFixture<JellyfinApplicationFactory>
{
    private const string Key = "a-secret-key";

    private static string? _owner;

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

        client.DefaultRequestHeaders.AddAuthHeader(_owner ??= await AuthHelper.CompleteStartupAsync(client));
        var app = new { Url = "nas:6767/", ApiKey = Key };
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("ConnectedApps", new { Bazarr = app }, token)).StatusCode);

        // Saving again without the key keeps it
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("ConnectedApps", new { Bazarr = new { Url = "nas:6768" } }, token)).StatusCode);
        var saved = await client.GetStringAsync("ConnectedApps", token);
        Assert.Contains("\"Url\":\"http://nas:6768\",\"HasApiKey\":true", saved, System.StringComparison.Ordinal);
        Assert.DoesNotContain(Key, saved, System.StringComparison.Ordinal);

        // Another computer does not get it, neither to try nor to keep
        var moved = await client.PostAsJsonAsync("ConnectedApps/Bazarr/Check", new { Url = "http://other.invalid:6767" }, token);
        Assert.Contains("\"State\":\"KeyNeeded\"", await moved.Content.ReadAsStringAsync(token), System.StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("ConnectedApps", new { Bazarr = new { Url = "http://other.invalid:6767" } }, token)).StatusCode);
        Assert.Contains("\"Url\":\"http://other.invalid:6767\",\"HasApiKey\":false", await client.GetStringAsync("ConnectedApps", token), System.StringComparison.Ordinal);

        // Where the setup was left is kept, also when an app is saved
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("ConnectedApps/SetupStep?step=SonarrFolder", null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("ConnectedApps/SetupStep?step=Nowhere", null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("ConnectedApps", new { }, token)).StatusCode);
        Assert.Contains("\"SetupStep\":\"SonarrFolder\"", await client.GetStringAsync("ConnectedApps", token), System.StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("System/Configuration/connectedapps", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("System/Configuration/ConnectedApps", token)).StatusCode);
    }

    [Fact]
    public async Task Everything_IsOnlyForAdministrators()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = _factory.CreateClient();
        owner.DefaultRequestHeaders.AddAuthHeader(_owner ??= await AuthHelper.CompleteStartupAsync(owner));
        using var created = await owner.PostAsJsonAsync("Users/New", new { Name = "guest", Password = "guest-password" }, token);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var guest = _factory.CreateClient();
        var device = AuthHelper.DummyAuthHeader.Replace("69420", "69422", System.StringComparison.Ordinal);
        guest.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, device);
        using var signedIn = await guest.PostAsJsonAsync("Users/AuthenticateByName", new { Username = "guest", Pw = "guest-password" }, token);
        var accessToken = (await signedIn.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("AccessToken").GetString();
        guest.DefaultRequestHeaders.Remove(AuthHelper.AuthHeaderName);
        guest.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, device + $", Token={accessToken}");

        foreach (var (client, expected) in new[] { (_factory.CreateClient(), HttpStatusCode.Unauthorized), (guest, HttpStatusCode.Forbidden) })
        {
            Assert.Equal(expected, (await client.GetAsync("ConnectedApps", token)).StatusCode);
            Assert.Equal(expected, (await client.PostAsJsonAsync("ConnectedApps", new { }, token)).StatusCode);
            Assert.Equal(expected, (await client.PostAsJsonAsync("ConnectedApps/Radarr/Check", new { Url = "http://nas.invalid", ApiKey = "x" }, token)).StatusCode);
            Assert.Equal(expected, (await client.GetAsync("ConnectedApps/Radarr/Health", token)).StatusCode);
            Assert.Equal(expected, (await client.GetAsync("ConnectedApps/Bazarr/Subtitles", token)).StatusCode);
            Assert.Equal(expected, (await client.PostAsJsonAsync("ConnectedApps/Bazarr/Subtitles", new { Languages = new[] { "cs" } }, token)).StatusCode);
            Assert.Equal(expected, (await client.PostAsync("ConnectedApps/SetupStep?step=Done", null, token)).StatusCode);
        }
    }
}
