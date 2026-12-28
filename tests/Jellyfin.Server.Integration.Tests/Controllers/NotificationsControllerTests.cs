using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class NotificationsControllerTests : IClassFixture<JellyfinApplicationFactory>
{
    private readonly JellyfinApplicationFactory _factory;
    private static string? _accessToken;

    public NotificationsControllerTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    public static TheoryData<string, string> Everything() => new()
    {
        { "GET", "Notifications" },
        { "GET", "Notifications/1" },
        { "POST", "Notifications/Read" },
        { "POST", "Notifications/Shown" },
        { "GET", "Notifications/Settings" },
        { "POST", "Notifications/Settings" },
        { "GET", "Notifications/Devices" },
        { "POST", "Notifications/Devices" },
        { "DELETE", $"Notifications/Devices/{Guid.NewGuid()}" },
        { "POST", $"Notifications/Devices/{Guid.NewGuid()}/Test" }
    };

    [Theory]
    [MemberData(nameof(Everything))]
    public async Task WithoutSigningIn_NothingAnswers(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        using var response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task FriendRequest_ReachesTheBell_AndNobodyElseCanTouchIt()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = _factory.CreateClient();
        owner.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(owner));
        var friend = await SignInAsync(owner, "friend", "69421");
        var stranger = await SignInAsync(owner, "stranger", "69422");
        var ownerId = (await owner.GetFromJsonAsync<JsonElement>("Users/Me", token)).GetProperty("Id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await friend.PostAsync("Friends/" + ownerId, null, token)).StatusCode);

        JsonElement bell = default;
        for (var i = 0; i < 50; i++)
        {
            bell = await owner.GetFromJsonAsync<JsonElement>("Notifications", token);
            if (bell.GetProperty("UnreadCount").GetInt32() == 1)
            {
                break;
            }

            await Task.Delay(100, token);
        }

        var found = Assert.Single(bell.GetProperty("Items").EnumerateArray());
        Assert.Equal("FriendAsked", found.GetProperty("Event").GetString());
        Assert.Equal("friend", found.GetProperty("Who").GetString());
        var id = found.GetProperty("Id").GetInt64();

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"Notifications/{id}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await stranger.PostAsJsonAsync("Notifications/Read", new { Ids = new[] { id } }, token)).StatusCode);
        Assert.Equal(1, (await owner.GetFromJsonAsync<JsonElement>("Notifications", token)).GetProperty("UnreadCount").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("Notifications/Read", new { }, token)).StatusCode);
        Assert.Equal(0, (await owner.GetFromJsonAsync<JsonElement>("Notifications", token)).GetProperty("UnreadCount").GetInt32());
    }

    [Fact]
    public async Task Settings_AndDevices()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = _factory.CreateClient();
        owner.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(owner));

        var saved = new { Choices = new[] { new { Kind = "Chat", Bell = true, Phone = true } }, HasQuietHours = true, QuietFrom = "22:30:00", QuietTo = "07:00:00", GroupsMayDisturb = true, ShowsChatText = false };
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("Notifications/Settings", saved, token)).StatusCode);
        var settings = await owner.GetFromJsonAsync<JsonElement>("Notifications/Settings", token);
        Assert.Equal("22:30:00", settings.GetProperty("QuietFrom").GetString());
        Assert.True(settings.GetProperty("Choices").EnumerateArray().Single(i => i.GetProperty("Kind").GetString() == "Chat").GetProperty("Phone").GetBoolean());

        // The private key is nowhere to be read, and an address that is no push service is refused
        var devices = await owner.GetStringAsync("Notifications/Devices", token);
        Assert.Contains("\"PublicKey\":\"B", devices, StringComparison.Ordinal);
        Assert.DoesNotContain("Private", devices, StringComparison.OrdinalIgnoreCase);
        var made = new { Endpoint = "https://127.0.0.1/x", PublicKey = "x", Secret = "x" };
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("Notifications/Devices", made, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"Notifications/Devices/{Guid.NewGuid()}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync($"Notifications/Devices/{Guid.NewGuid()}/Test", null, token)).StatusCode);
    }

    private async Task<HttpClient> SignInAsync(HttpClient owner, string name, string device)
    {
        var token = TestContext.Current.CancellationToken;
        using var created = await owner.PostAsJsonAsync("Users/New", new { Name = name, Password = name + "-password" }, token);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var header = AuthHelper.DummyAuthHeader.Replace("69420", device, StringComparison.Ordinal);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, header);
        using var signedIn = await client.PostAsJsonAsync("Users/AuthenticateByName", new { Username = name, Pw = name + "-password" }, token);
        var accessToken = (await signedIn.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("AccessToken").GetString();
        client.DefaultRequestHeaders.Remove(AuthHelper.AuthHeaderName);
        client.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, $"{header}, Token={accessToken}");
        return client;
    }
}
