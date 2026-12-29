using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class WatchInvitationTests : IClassFixture<JellyfinApplicationFactory>
{
    private readonly JellyfinApplicationFactory _factory;
    private static string? _accessToken;

    public WatchInvitationTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Invitation_WorksForPeopleWithAnAccountAndTellsOthersNothing()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = _factory.CreateClient();
        owner.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(owner));
        var guest = await SignInAsync(_factory, owner, "guest", "69431", "CreateAndJoinGroups");
        var outsider = await SignInAsync(_factory, owner, "outsider", "69432", "CreateAndJoinGroups");
        var excluded = await SignInAsync(_factory, owner, "excluded", "69433", "None");
        var nobody = _factory.CreateClient();

        using var made = await owner.PostAsJsonAsync("WatchTogether/Groups", new { UserIds = Array.Empty<string>() }, token);
        var group = (await made.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("Id").GetString();
        using var named = await owner.PostAsJsonAsync("WatchTogether/Groups/" + group, new { Name = "Secret evening", BehindMode = "CatchUp" }, token);
        Assert.Equal(HttpStatusCode.NoContent, named.StatusCode);
        var place = $"WatchTogether/Groups/{group}/Invitations";
        using var created = await owner.PostAsync(place, null, token);
        var invitation = await created.Content.ReadFromJsonAsync<JsonElement>(token);
        var right = new { Code = invitation.GetProperty("Code").GetString() };
        var id = invitation.GetProperty("Id").GetString();

        // Without an account the right code and a wrong one get the very same answer
        foreach (var path in new[] { "WatchTogether/Invitations/Open", "WatchTogether/Invitations/Join" })
        {
            using var withRight = await nobody.PostAsJsonAsync(path, right, token);
            using var withWrong = await nobody.PostAsJsonAsync(path, new { Code = "x" }, token);
            Assert.Equal(HttpStatusCode.Unauthorized, withRight.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, withWrong.StatusCode);
            Assert.Equal(await withWrong.Content.ReadAsStringAsync(token), await withRight.Content.ReadAsStringAsync(token));
            Assert.Equal(HttpStatusCode.Forbidden, (await excluded.PostAsJsonAsync(path, right, token)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync(place, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.PostAsync(place, null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.DeleteAsync($"{place}/{id}", token)).StatusCode);

        // An account alone is not enough
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(place, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync(place, null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.DeleteAsync($"{place}/{id}", token)).StatusCode);
        using var guessed = await outsider.PostAsJsonAsync("WatchTogether/Invitations/Open", new { Code = id }, token);
        Assert.Equal(HttpStatusCode.NotFound, guessed.StatusCode);
        Assert.DoesNotContain("Secret", await guessed.Content.ReadAsStringAsync(token), StringComparison.Ordinal);

        using var opened = await guest.PostAsJsonAsync("WatchTogether/Invitations/Open", right, token);
        var preview = await opened.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("Secret evening", preview.GetProperty("Group").GetProperty("Name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsJsonAsync("WatchTogether/Invitations/Join", right, token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(place, token)).StatusCode);
        Assert.DoesNotContain(right.Code!, await guest.GetStringAsync(place, token), StringComparison.Ordinal);

        // Not friends by that, and nothing the owner may do
        Assert.Equal(0, (await guest.GetFromJsonAsync<JsonElement>("WatchTogether/People", token)).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.PostAsJsonAsync("Users/New", new { Name = "more" }, token)).StatusCode);

        // The new member may switch it off
        Assert.Equal(HttpStatusCode.NoContent, (await guest.DeleteAsync($"{place}/{id}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync("WatchTogether/Invitations/Join", right, token)).StatusCode);

        // Guessing ends soon
        var last = HttpStatusCode.NotFound;
        for (var i = 0; i < 30 && last == HttpStatusCode.NotFound; i++)
        {
            last = (await outsider.PostAsJsonAsync("WatchTogether/Invitations/Open", new { Code = new string('A', 43) }, token)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    internal static async Task<HttpClient> SignInAsync(JellyfinApplicationFactory factory, HttpClient owner, string name, string device, string access)
    {
        var token = TestContext.Current.CancellationToken;
        using var created = await owner.PostAsJsonAsync("Users/New", new { Name = name, Password = name + "-password" }, token);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var user = await created.Content.ReadFromJsonAsync<JsonElement>(token);
        var policy = System.Text.Json.Nodes.JsonNode.Parse(user.GetProperty("Policy").GetRawText())!.AsObject();
        policy["SyncPlayAccess"] = access;
        using var changed = await owner.PostAsJsonAsync($"Users/{user.GetProperty("Id").GetString()}/Policy", policy, token);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        var header = AuthHelper.DummyAuthHeader.Replace("69420", device, StringComparison.Ordinal);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, header);
        using var signedIn = await client.PostAsJsonAsync("Users/AuthenticateByName", new { Username = name, Pw = name + "-password" }, token);
        var accessToken = (await signedIn.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("AccessToken").GetString();
        client.DefaultRequestHeaders.Remove(AuthHelper.AuthHeaderName);
        client.DefaultRequestHeaders.Add(AuthHelper.AuthHeaderName, $"{header}, Token={accessToken}");
        return client;
    }
}
