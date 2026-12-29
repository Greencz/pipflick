using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class WatchChoosingTests : IClassFixture<JellyfinApplicationFactory>
{
    private readonly JellyfinApplicationFactory _factory;

    public WatchChoosingTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task VotesPlansAndReactions_AreForTheGroupOnly()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = _factory.CreateClient();
        owner.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(owner));
        var outsider = await WatchInvitationTests.SignInAsync(_factory, owner, "stranger", "69442", "CreateAndJoinGroups");
        var excluded = await WatchInvitationTests.SignInAsync(_factory, owner, "nogroups", "69443", "None");
        var nobody = _factory.CreateClient();

        using var made = await owner.PostAsJsonAsync("WatchTogether/Groups", new { UserIds = Array.Empty<string>() }, token);
        var place = "WatchTogether/Groups/" + (await made.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("Id").GetString();
        var pick = new { Link = new { Url = "https://example.org/secret.mp4", Kind = "File", Title = "Secret" } };
        var plan = new { StartsAt = DateTime.UtcNow.AddDays(1), Pick = pick };

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(owner, "POST", place + "/Suggestions", pick, token));
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(owner, "POST", place + "/Plan", plan, token));
        var suggestions = await owner.GetFromJsonAsync<JsonElement>(place + "/Suggestions", token);
        var one = place + "/Suggestions/" + Assert.Single(suggestions.EnumerateArray().ToList()).GetProperty("Id").GetString();

        var calls = new (string Method, string Path, object? Body)[]
        {
            ("GET", place + "/Suggestions", null),
            ("POST", place + "/Suggestions", pick),
            ("DELETE", one, null),
            ("POST", one + "/Vote", new { IsWanted = true }),
            ("POST", place + "/Suggestions/Decide", new { LeadingIds = Array.Empty<string>() }),
            ("POST", place + "/Suggestions/Finish?isNext=true", null),
            ("POST", place + "/Watchable", new[] { Guid.NewGuid() }),
            ("POST", place + "/Plan", plan),
            ("POST", place + "/Plan/Answer", new { IsComing = true }),
            ("DELETE", place + "/Plan", null),
            ("POST", "WatchTogether/Reactions", new { Reaction = "Laugh" })
        };
        foreach (var (method, path, body) in calls)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(nobody, method, path, body, token));
            Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(excluded, method, path, body, token));
            Assert.Equal(HttpStatusCode.NotFound, await SendAsync(outsider, method, path, body, token));
        }

        // Nothing of that changed anything
        var group = Assert.Single((await owner.GetFromJsonAsync<JsonElement>("WatchTogether/Groups", token)).EnumerateArray().ToList());
        Assert.Equal(1, group.GetProperty("SuggestionCount").GetInt32());
        Assert.Equal("Secret", group.GetProperty("Plan").GetProperty("Pick").GetProperty("Name").GetString());
        Assert.EndsWith("Z", group.GetProperty("Plan").GetProperty("StartsAt").GetString(), StringComparison.Ordinal);

        // What makes no sense is refused
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(owner, "POST", place + "/Plan", new { StartsAt = DateTime.UtcNow.AddMinutes(-1) }, token));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(owner, "POST", place + "/Suggestions", new { }, token));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(owner, "POST", "WatchTogether/Reactions", new { }, token));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(owner, "POST", "WatchTogether/Reactions", new { Reaction = 99 }, token));

        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(owner, "POST", place + "/Watchable", Enumerable.Range(0, 201).Select(_ => Guid.NewGuid()).ToList(), token));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(owner, "POST", place + "/Watchable", new[] { Guid.NewGuid() }, token));

        // Nobody watches yet, so there is nobody to react to
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(owner, "POST", "WatchTogether/Reactions", new { Reaction = "Laugh" }, token));

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(owner, "DELETE", place + "/Plan", null, token));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(owner, "DELETE", place + "/Plan", null, token));
    }

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, string method, string path, object? body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Content = body is null ? null : JsonContent.Create(body);
        using var response = await client.SendAsync(request, token);
        return response.StatusCode;
    }
}
