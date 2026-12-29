using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class RequestsControllerTests : IClassFixture<JellyfinApplicationFactory>
{
    private static readonly string _request = $"Requests/{Guid.NewGuid()}";

    private readonly JellyfinApplicationFactory _factory;

    public RequestsControllerTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    public static TheoryData<string, string> Everything() => new()
    {
        { "GET", "Requests" },
        { "GET", "Requests/Search?term=metropolis" },
        { "GET", "Requests/Series/371980" },
        { "GET", "Requests/Movie/19" },
        { "GET", "Requests/Settings" },
        { "GET", "Requests/Discover?kind=Movie" },
        { "GET", "Requests/About?kind=Movie&externalId=19" },
        { "GET", "Requests/Qualities?kind=Movie&externalId=19" },
        { "GET", $"Items/{Guid.NewGuid()}/Replacement" },
        { "POST", "Requests/Quality" },
        { "POST", _request + "/Hidden?isHidden=true" },
        { "POST", $"Lists/{Guid.NewGuid()}/Wishes/Movie/19" },
        { "DELETE", $"Lists/{Guid.NewGuid()}/Wishes/Movie/19" },
        { "POST", "Requests" },
        { "POST", "Requests/Seen" },
        { "POST", "Requests/Settings" },
        { "POST", _request + "/Approve" },
        { "POST", _request + "/Decline" },
        { "POST", _request + "/Retry" },
        { "DELETE", _request }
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
    public async Task Friend_CanNeitherDecideNorChangeSettings()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = _factory.CreateClient();
        owner.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(owner));
        using var created = await owner.PostAsJsonAsync("Users/New", new { Name = "friend", Password = "friend-password" }, token);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var friend = _factory.CreateClient();
        friend.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader.Replace("69420", "69421", StringComparison.Ordinal));
        using var signedIn = await friend.PostAsJsonAsync("Users/AuthenticateByName", new { Username = "friend", Pw = "friend-password" }, token);
        var accessToken = (await signedIn.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("AccessToken").GetString();
        friend.DefaultRequestHeaders.Remove(AuthHelper.AuthHeaderName);
        friend.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader.Replace("69420", "69421", StringComparison.Ordinal) + $", Token={accessToken}");

        Assert.Equal(HttpStatusCode.OK, (await friend.GetAsync("Requests", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.GetAsync("Requests/Settings", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.PostAsJsonAsync("Requests/Settings", new { NeedsApproval = false, KeepFreeGigabytes = 0 }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.PostAsync(_request + "/Approve", null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.PostAsJsonAsync(_request + "/Decline", new { }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.DeleteAsync(_request + "?deleteFiles=true", token)).StatusCode);

        // Not a word about whether somebody else asked for it
        Assert.Equal(HttpStatusCode.NotFound, (await friend.DeleteAsync(_request, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.PostAsync(_request + "/Retry", null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.PostAsync(_request + "/Hidden?isHidden=true", null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.GetAsync($"Items/{Guid.NewGuid()}/Replacement", token)).StatusCode);
        using var change = await friend.PostAsJsonAsync("Requests/Quality", new { Kind = "Movie", ExternalId = 19, Quality = "FullHd" }, token);
        Assert.NotEqual(HttpStatusCode.OK, change.StatusCode);
        Assert.True((int)change.StatusCode < 500);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.DeleteAsync($"Lists/{Guid.NewGuid()}/Wishes/Movie/19", token)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("Requests/Settings", new { NeedsApproval = true, KeepFreeGigabytes = 20 }, token)).StatusCode);
        Assert.Contains("\"NeedsApproval\":true,\"KeepFreeGigabytes\":20", await owner.GetStringAsync("Requests/Settings", token), StringComparison.Ordinal);
    }
}
