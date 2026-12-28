using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Requests;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using MediaBrowser.Model.Requests;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Social;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Requests;

public sealed class MediaRequestsTests : SqliteDbTestFixture
{
    private const int Film = 19;
    private const int Show = 371980;

    private readonly User _owner = new("owner", "provider", "provider");
    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly List<(Guid User, SocialUpdate Update)> _told = [];
    private readonly List<(HttpMethod Method, string Path, JsonNode? Body)> _sent = [];
    private readonly List<BaseItem> _library = [];
    private readonly MediaRequests _requests;
    private bool _isRadarrDown;

    public MediaRequestsTests()
    {
        _owner.SetPermission(PermissionKind.IsAdministrator, true);
        var everyone = new[] { _owner, _anna, _ben };
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(everyone);
            context.SaveChanges();
        }

        var users = new Mock<IUserManager>();
        users.Setup(m => m.GetUsers()).Returns(everyone);
        users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => everyone.FirstOrDefault(user => user.Id.Equals(id)));
        var sessions = new Mock<ISessionManager>();
        sessions
            .Setup(m => m.SendMessageToUserSessions(It.IsAny<List<Guid>>(), SessionMessageType.Social, It.IsAny<SocialUpdate>(), It.IsAny<CancellationToken>()))
            .Callback((List<Guid> to, SessionMessageType _, SocialUpdate update, CancellationToken _) => _told.AddRange(to.Select(i => (i, update))))
            .Returns(Task.CompletedTask);
        var library = new Mock<ILibraryManager>();
        library.Setup(m => m.GetItemList(It.IsAny<InternalItemsQuery>())).Returns((InternalItemsQuery query) => query.DtoOptions.ContainsField(ItemFields.ProviderIds) ? _library : []);
        library.Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>())).Returns((Guid id, Guid _) => _library.FirstOrDefault(i => i.Id.Equals(id)));

        var apps = new Mock<IConnectedApps>();
        apps.Setup(m => m.IsSet(It.IsAny<ConnectedAppKind>())).Returns(true);
        apps.Setup(m => m.Options).Returns(new ConnectedAppsOptions());
        // The most general one first, because it would answer for the others too
        apps.Setup(m => m.SendAsync<JsonNode>(It.IsAny<ConnectedAppKind>(), It.IsAny<HttpMethod>(), It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Returns((ConnectedAppKind app, HttpMethod method, string path, object? body, TimeSpan? _, CancellationToken _) => Answer<JsonNode>(app, method, path, body));
        apps.Setup(m => m.SendAsync<JsonArray>(It.IsAny<ConnectedAppKind>(), It.IsAny<HttpMethod>(), It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Returns((ConnectedAppKind app, HttpMethod method, string path, object? body, TimeSpan? _, CancellationToken _) => Answer<JsonArray>(app, method, path, body));
        apps.Setup(m => m.SendAsync<JsonObject>(It.IsAny<ConnectedAppKind>(), It.IsAny<HttpMethod>(), It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Returns((ConnectedAppKind app, HttpMethod method, string path, object? body, TimeSpan? _, CancellationToken _) => Answer<JsonObject>(app, method, path, body));

        _requests = new MediaRequests(CreateDbContextFactory(), apps.Object, users.Object, sessions.Object, library.Object, Mock.Of<ILibraryMonitor>(), NullLogger<MediaRequests>.Instance);
    }

    [Fact]
    public async Task Ask_WaitsForTheOwner()
    {
        Assert.True(await AskAsync(_anna, MediaRequestKind.Movie, Film));
        Assert.Contains((_owner.Id, new SocialUpdate(SocialPart.Requests, "anna", "Metropolis", MediaRequestState.Waiting)), _told);
        Assert.Empty(_sent);

        // Asking again changes nothing, and what others asked for is their thing
        Assert.True(await AskAsync(_anna, MediaRequestKind.Movie, Film));
        var request = Assert.Single(await GetAsync(_owner));
        Assert.Equal(("anna", MediaRequestState.Waiting, "Metropolis", 1927), (request.UserName, request.State, request.Title, request.Year));
        Assert.Equal("https://image.tmdb.org/t/p/w342/a.jpg", request.PosterUrl);
        Assert.Empty(await GetAsync(_ben));
        Assert.False(await _requests.RemoveAsync(_ben.Id, request.Id));

        Assert.True(await _requests.ApproveAsync(request.Id, CancellationToken.None));
        var (method, path, body) = Assert.Single(_sent);
        Assert.Equal((HttpMethod.Post, "/api/v3/movie"), (method, path));
        Assert.Equal("""[4,"/media/movies",true,true]""", Pick(body, "qualityProfileId", "rootFolderPath", "monitored", "addOptions.searchForMovie"));
        Assert.Equal((_anna.Id, new SocialUpdate(SocialPart.Requests, null, "Metropolis", MediaRequestState.OnItsWay)), _told.Last(i => i.User.Equals(_anna.Id)));
        request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaRequestState.OnItsWay, 75, true), (request.State, request.Progress, request.IsNews));

        await _requests.MarkSeenAsync(_anna.Id);
        Assert.False(Assert.Single(await GetAsync(_anna)).IsNews);

        // A second yes does not download it twice
        Assert.True(await _requests.ApproveAsync(request.Id, CancellationToken.None));
        Assert.Single(_sent);
    }

    [Fact]
    public async Task Ask_ByTheOwner_NeedsNoYesAndCountsForOthers()
    {
        await AskAsync(_anna, MediaRequestKind.Movie, Film);
        Assert.True(await AskAsync(_owner, MediaRequestKind.Movie, Film));
        Assert.Equal(MediaRequestState.OnItsWay, Assert.Single(await GetAsync(_anna)).State);
        Assert.Single(_sent);
    }

    [Fact]
    public async Task Ask_WhenTheAppIsDown_LeavesNothingBehind()
    {
        await AskAsync(_anna, MediaRequestKind.Movie, Film);
        var request = Assert.Single(await GetAsync(_owner));
        _isRadarrDown = true;
        await Assert.ThrowsAsync<ConnectedAppException>(() => _requests.ApproveAsync(request.Id, CancellationToken.None));
        Assert.Equal(MediaRequestState.Waiting, Assert.Single(await GetAsync(_owner)).State);
        await Assert.ThrowsAsync<ConnectedAppException>(() => AskAsync(_owner, MediaRequestKind.Movie, Film));
        Assert.Single(await GetAsync(_owner));

        var found = await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None);
        Assert.True(found.IsIncomplete);
        Assert.Equal("Severance", Assert.Single(found.Items).Title);
    }

    [Fact]
    public async Task Decline_CanBeAskedAgain()
    {
        await AskAsync(_anna, MediaRequestKind.Movie, Film);
        var id = Assert.Single(await GetAsync(_owner)).Id;
        Assert.True(await _requests.DeclineAsync(id));
        Assert.False(await _requests.DeclineAsync(id));
        Assert.Equal(MediaRequestState.Declined, Assert.Single(await GetAsync(_anna)).State);
        Assert.Equal(MediaRequestState.Declined, (await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None)).Items[0].State);

        await AskAsync(_anna, MediaRequestKind.Movie, Film);
        Assert.Equal(MediaRequestState.Waiting, Assert.Single(await GetAsync(_anna)).State);
        Assert.True(await _requests.RemoveAsync(_anna.Id, id));
        Assert.Empty(await GetAsync(_owner));
    }

    [Theory]
    [InlineData(MediaRequestSeasons.All, "all", "[false,true,true,true]")]
    [InlineData(MediaRequestSeasons.First, "firstSeason", "[false,true,false,false]")]
    [InlineData(MediaRequestSeasons.Latest, "lastSeason", "[false,false,false,true]")]
    public async Task Ask_ForASeries_OnlyGetsTheSeasonsWanted(MediaRequestSeasons seasons, string monitor, string watched)
    {
        Assert.True(await _requests.AskAsync(_owner.Id, MediaRequestKind.Series, Show, seasons, CancellationToken.None));
        var body = Assert.Single(_sent).Body;
        Assert.Equal($"[\"{monitor}\"]", Pick(body, "addOptions.monitor"));
        Assert.Equal(watched, JsonSerializer.Serialize(body!["seasons"]!.AsArray().Select(i => i!["monitored"]!.GetValue<bool>())));
    }

    [Fact]
    public async Task Search_LeavesOutWhatIsHere()
    {
        var found = await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None);
        Assert.Equal([Film, 2, Show], found.Items.Select(i => i.ExternalId));
        Assert.Equal("https://image.tmdb.org/t/p/w342/a.jpg", found.Items[0].PosterUrl);
        Assert.Equal("https://artworks.thetvdb.com/banners/v4/series/1/posters/b_t.jpg", found.Items[2].PosterUrl);
        Assert.Equal(3, found.Items[2].SeasonCount);

        AddToLibrary();
        found = await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None);
        Assert.Equal([2, Show], found.Items.Select(i => i.ExternalId));
    }

    [Fact]
    public async Task Arrival_IsToldToWhoAsked()
    {
        await AskAsync(_anna, MediaRequestKind.Movie, Film);
        await _requests.ApproveAsync(Assert.Single(await GetAsync(_owner)).Id, CancellationToken.None);
        await _requests.LookForArrivalsAsync(CancellationToken.None);
        Assert.Equal(MediaRequestState.OnItsWay, Assert.Single(await GetAsync(_anna)).State);

        var film = AddToLibrary();
        await _requests.LookForArrivalsAsync(CancellationToken.None);
        Assert.Equal((_anna.Id, new SocialUpdate(SocialPart.Requests, null, "Metropolis", MediaRequestState.Arrived)), _told[^1]);
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaRequestState.Arrived, film.Id, true), (request.State, request.ItemId, request.IsNews));

        // Told once only
        var count = _told.Count;
        await _requests.LookForArrivalsAsync(CancellationToken.None);
        Assert.Equal(count, _told.Count);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _requests.Dispose();
        }

        base.Dispose(disposing);
    }

    private static string Pick(JsonNode? body, params string[] paths)
        => JsonSerializer.Serialize(paths.Select(path => path.Split('.').Aggregate(body, (node, name) => node?[name])));

    private Movie AddToLibrary()
    {
        var film = new Movie { Id = Guid.NewGuid() };
        film.SetProviderId(MetadataProvider.Tmdb, Film.ToString(CultureInfo.InvariantCulture));
        _library.Add(film);
        return film;
    }

    private Task<bool> AskAsync(User user, MediaRequestKind kind, int id)
        => _requests.AskAsync(user.Id, kind, id, MediaRequestSeasons.All, CancellationToken.None);

    private async Task<IReadOnlyList<MediaRequestDto>> GetAsync(User user)
        => (await _requests.GetAsync(user.Id, CancellationToken.None)).Items;

    private Task<T?> Answer<T>(ConnectedAppKind app, HttpMethod method, string path, object? body)
        where T : JsonNode
    {
        if (_isRadarrDown && app == ConnectedAppKind.Radarr)
        {
            return Task.FromException<T?>(new ConnectedAppException(ConnectedAppState.Unreachable, "No answer"));
        }

        if (method != HttpMethod.Get)
        {
            _sent.Add((method, path, JsonSerializer.SerializeToNode(body)));
            return Task.FromResult<T?>(null);
        }

        const string FilmJson = """{"title":"Metropolis","tmdbId":19,"imdbId":"tt0017136","year":1927,"ratings":{"imdb":{"votes":190000}},"overview":"A city.","remotePoster":"https://image.tmdb.org/t/p/original/a.jpg"}""";
        const string OthersJson = """{"title":"Metropolis","tmdbId":2,"year":2015,"ratings":{"imdb":{"votes":3}}},{"title":"metropolis","tmdbId":3}""";
        const string ShowJson = """{"title":"Severance","tvdbId":371980,"year":2022,"remotePoster":"https://artworks.thetvdb.com/banners/v4/series/1/posters/b.jpg","seasons":[{"seasonNumber":0,"monitored":false},{"seasonNumber":1,"monitored":true},{"seasonNumber":2,"monitored":true},{"seasonNumber":3,"monitored":true}]}""";
        var json = path.Split('?')[0] switch
        {
            "/api/v3/movie/lookup" => $"[{OthersJson},{FilmJson}]",
            "/api/v3/movie/lookup/tmdb" => FilmJson.Replace("\"remotePoster\":\"https://image.tmdb.org/t/p/original/a.jpg\"", "\"images\":[{\"coverType\":\"fanart\",\"remoteUrl\":\"x\"},{\"coverType\":\"poster\",\"remoteUrl\":\"https://image.tmdb.org/t/p/original/a.jpg\"}]", StringComparison.Ordinal),
            "/api/v3/series/lookup" => $"[{ShowJson}]",
            "/api/v3/qualityprofile" => """[{"id":4,"name":"HD"}]""",
            "/api/v3/rootfolder" => """[{"path":"/media/movies"}]""",
            "/api/v3/queue" when app == ConnectedAppKind.Radarr => """{"records":[{"size":200,"sizeleft":50,"movie":{"tmdbId":19}}]}""",
            "/api/v3/queue" => """{"records":[]}""",
            _ => "[]"
        };
        return Task.FromResult((T?)JsonNode.Parse(json));
    }
}
