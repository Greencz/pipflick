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
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Item;
using Jellyfin.Server.Implementations.Tests.Notifications;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Requests;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Requests;

public sealed class MediaRequestsTests : SqliteDbTestFixture
{
    private const int Film = FakeApps.Film;
    private const int Show = FakeApps.Show;

    private readonly User _owner = new("owner", "provider", "provider");
    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly List<MediaRequestNewsEventArgs> _news = [];
    private readonly List<BaseItem> _library = [];
    private readonly HashSet<Guid> _friendsOfBen = [];
    private readonly Mock<IMediaCatalog> _catalog = new();
    private readonly Mock<ISubtitleFinder> _subtitles = new();
    private readonly Mock<ISavedLists> _lists = new();
    private readonly FakeApps _apps = new();
    private readonly Mock<ILibraryMonitor> _monitor = new();
    private readonly Clock _clock = new();
    private readonly MediaRequests _requests;
    private MediaRequestsOptions _options = new();
    private Action<MediaRequestNewsEventArgs>? _onNews;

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
        var events = new Mock<IEventManager>();
        events.Setup(m => m.PublishAsync(It.IsAny<MediaRequestNewsEventArgs>())).Callback((MediaRequestNewsEventArgs news) =>
        {
            _news.Add(news);
            _onNews?.Invoke(news);
        }).Returns(Task.CompletedTask);
        var library = new Mock<ILibraryManager>();
        library.Setup(m => m.GetItemList(It.IsAny<InternalItemsQuery>())).Returns((InternalItemsQuery query) => _library.Where(i => query.IncludeItemTypes.Contains(i.GetBaseItemKind())).ToList());
        library.Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>())).Returns((Guid id, Guid _) => _library.FirstOrDefault(i => i.Id.Equals(id)));
        library.Setup(m => m.GetVirtualFolders()).Returns([]);
        var configuration = new Mock<IConfigurationManager>();
        configuration.Setup(m => m.GetConfiguration(MediaRequestsOptions.ConfigurationKey)).Returns(() => _options);
        configuration.Setup(m => m.SaveConfiguration(MediaRequestsOptions.ConfigurationKey, It.IsAny<object>())).Callback((string _, object options) => _options = (MediaRequestsOptions)options);
        var friends = new Mock<IFriends>();
        friends.Setup(m => m.GetFriendIds(It.IsAny<Guid>())).Returns((Guid id) => id.Equals(_ben.Id) ? _friendsOfBen : []);
        _catalog.Setup(m => m.GetSeasonsAsync(95396, It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<int, (int Episodes, DateTime? DateOut)> { [1] = (3, null), [2] = (3, null), [3] = (3, null) });

        _requests = new MediaRequests(
            CreateDbContextFactory(),
            configuration.Object,
            _apps,
            _catalog.Object,
            friends.Object,
            _lists.Object,
            users.Object,
            Mock.Of<ISessionManager>(),
            events.Object,
            library.Object,
            _monitor.Object,
            _subtitles.Object,
            _clock,
            NullLogger<MediaRequests>.Instance);
    }

    [Fact]
    public async Task Ask_DownloadsStraightAway()
    {
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskAsync(_anna));
        var (method, path, body) = Assert.Single(_apps.Sent);
        Assert.Equal((HttpMethod.Post, "/api/v3/movie"), (method, path));
        Assert.Equal("""[4,"/media/movies",true,true]""", Pick(body, "qualityProfileId", "rootFolderPath", "monitored", "addOptions.searchForMovie"));

        // The owner hears about it, and who asked has the answer already
        var news = Assert.Single(_news);
        Assert.Equal((MediaRequestNews.Started, "anna", "Metropolis"), (news.News, news.AskedBy, news.Title));
        Assert.Equal([_owner.Id], news.UserIds);

        // Asking again changes nothing
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskAsync(_anna));
        Assert.Single(_apps.Sent);
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal(("Metropolis", 1927, MediaRequestStep.Searching, MediaRequestProblem.None), (request.Title, request.Year, request.Step, request.Problem));
        Assert.Equal("https://image.tmdb.org/t/p/w342/a.jpg", request.PosterUrl);
        Assert.Equal(MediaAskOutcome.NotFound, await _requests.AskAsync(_anna.Id, new MediaAsk(MediaRequestKind.Movie, 12345, null, false, false), CancellationToken.None));
    }

    [Fact]
    public async Task Ask_WithAskMeFirst_WaitsForTheOwner()
    {
        _options.NeedsApproval = true;
        Assert.Equal(MediaAskOutcome.WaitsForAnswer, await AskAsync(_anna));
        Assert.Empty(_apps.Sent);
        Assert.Equal(MediaRequestNews.Asked, _news[^1].News);
        var request = Assert.Single(await GetAsync(_owner));
        Assert.Equal(("anna", MediaRequestState.Waiting), (request.UserName, request.State));

        // Looking around does not answer for the owner
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal(MediaRequestState.Waiting, Assert.Single(await GetAsync(_owner)).State);
        Assert.Empty(_apps.Sent);

        Assert.Equal(MediaAskOutcome.OnItsWay, await _requests.ApproveAsync(request.Id, CancellationToken.None));
        Assert.Equal((MediaRequestNews.Approved, _anna.Id), (_news[^1].News, Assert.Single(_news[^1].UserIds)));
        Assert.True(Assert.Single(await GetAsync(_anna)).IsNews);
        await _requests.MarkSeenAsync(_anna.Id);
        Assert.False(Assert.Single(await GetAsync(_anna)).IsNews);

        // A second yes does not download it twice
        Assert.Equal(MediaAskOutcome.OnItsWay, await _requests.ApproveAsync(request.Id, CancellationToken.None));
        Assert.Single(_apps.Sent);
    }

    [Fact]
    public async Task AskMeFirst_TurnedOff_StartsWhatWaits()
    {
        _options.NeedsApproval = true;
        await AskAsync(_anna);
        await _requests.DeclineAsync(_owner.Id, Assert.Single(await GetAsync(_anna)).Id, "No", false, CancellationToken.None);
        await AskAsync(_ben);
        await AskShowAsync(_ben, 1);
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _onNews = _ =>
        {
            if (_news.Count(i => i.News == MediaRequestNews.Approved) == 2)
            {
                bothStarted.TrySetResult();
            }
        };
        await _requests.StartAsync(CancellationToken.None);
        _requests.SaveSettings(new MediaRequestsOptions { NeedsApproval = false });

        // Nobody has to wait for the next look, which comes once a minute. Nothing is read meanwhile: the tests
        // share one connection to the database, and two threads on it get in each other's way.
        await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await _requests.StopAsync(CancellationToken.None);
        var all = await GetAsync(_ben);
        Assert.Equal(2, all.Count);
        Assert.All(all, i => Assert.Equal((MediaRequestState.OnItsWay, true), (i.State, i.IsNews)));
        Assert.Equal(2, _news.Count(i => i.News == MediaRequestNews.Approved && i.UserIds.Contains(_ben.Id)));
        Assert.Equal(["/api/v3/movie", "/api/v3/series"], _apps.Sent.Select(i => i.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AskMeFirst_TurnedOff_LeavesDeclinedAlone()
    {
        _options.NeedsApproval = true;
        await AskAsync(_anna);
        await _requests.DeclineAsync(_owner.Id, Assert.Single(await GetAsync(_anna)).Id, "No", false, CancellationToken.None);
        _options.NeedsApproval = false;
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal(MediaRequestState.Declined, Assert.Single(await GetAsync(_anna)).State);
        Assert.Empty(_apps.Sent);
    }

    [Fact]
    public async Task AskMeFirst_TurnedOffWithAFullDisk_SaysThatItWaitsForRoom()
    {
        _options.NeedsApproval = true;
        _apps.FreeBytes = 1;
        await AskAsync(_anna);
        await AskShowAsync(_anna, 1);
        Assert.Equal((MediaRequestState.Waiting, MediaRequestProblem.None), await SearchAsync());

        _options.NeedsApproval = false;
        await _requests.LookAsync(CancellationToken.None);
        Assert.All(await GetAsync(_anna), i => Assert.Equal((MediaRequestState.Waiting, MediaRequestProblem.NoSpace), (i.State, i.Problem)));

        // The same is said wherever the film turns up
        Assert.Equal((MediaRequestState.Waiting, MediaRequestProblem.NoSpace), await SearchAsync());
        var season = (await _requests.GetSeasonsAsync(_anna.Id, Show, CancellationToken.None))!.Seasons[0];
        Assert.Equal((MediaRequestState.Waiting, MediaRequestProblem.NoSpace), (season.State, season.Problem));
        Assert.Equal(MediaAskOutcome.WaitsForSpace, await AskShowAsync(_anna, 1));
        Assert.Empty(_apps.Sent);

        _apps.FreeBytes = 900_000_000_000;
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal((MediaRequestState.OnItsWay, MediaRequestProblem.None), await SearchAsync());

        async Task<(MediaRequestState State, MediaRequestProblem Problem)> SearchAsync()
        {
            var found = await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None);
            return (found.Items[0].State, found.Items[0].Problem);
        }
    }

    [Fact]
    public async Task Ask_ByTheOwner_NeedsNoYesAndCountsForOthers()
    {
        _options.NeedsApproval = true;
        await AskAsync(_anna);
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskAsync(_owner));
        Assert.Equal(MediaRequestState.OnItsWay, Assert.Single(await GetAsync(_anna)).State);

        // What is on its way anyway needs no answer either
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskAsync(_ben));
        Assert.Single(_apps.Sent);
    }

    [Fact]
    public async Task Others_CannotSeeCancelOrRetry()
    {
        await AskAsync(_anna);
        var id = Assert.Single(await GetAsync(_anna)).Id;
        Assert.Empty(await GetAsync(_ben));
        Assert.Equal(MediaRemoveResult.NotFound, await _requests.RemoveAsync(_ben.Id, id, false, CancellationToken.None));
        Assert.Equal(MediaAskOutcome.NotFound, await _requests.RetryAsync(_ben.Id, id, CancellationToken.None));
        Assert.Single(await GetAsync(_anna));
        Assert.Single(_apps.Movies);
    }

    [Fact]
    public async Task Ask_WhenTheAppIsDown_LeavesNothingBehind()
    {
        _apps.IsDown = true;
        await Assert.ThrowsAsync<ConnectedAppException>(() => AskAsync(_anna));
        Assert.Empty(await GetAsync(_owner));

        var found = await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None);
        Assert.True(found.IsIncomplete);
        Assert.Equal("Severance", Assert.Single(found.Items).Title);

        // What could not be stopped is not said to be stopped
        _apps.IsDown = false;
        await AskAsync(_anna);
        var id = Assert.Single(await GetAsync(_anna)).Id;
        _apps.IsDown = true;
        await Assert.ThrowsAsync<ConnectedAppException>(() => _requests.RemoveAsync(_anna.Id, id, false, CancellationToken.None));
        Assert.Single(await GetAsync(_owner));
    }

    [Fact]
    public async Task FullDisk_HoldsRequestsUntilThereIsRoom()
    {
        _apps.FreeBytes = 50_000_000_100;
        _apps.Download(1, 99);
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskAsync(_owner));
        await _requests.RemoveAsync(_owner.Id, Assert.Single(await GetAsync(_owner)).Id, false, CancellationToken.None);
        _apps.Sent.Clear();

        // What is still coming needs room too: 50 bytes are left of that download
        _apps.FreeBytes = 50_000_000_049;
        Assert.Equal(MediaAskOutcome.WaitsForSpace, await AskAsync(_anna));
        Assert.Empty(_apps.Sent);
        Assert.Equal((MediaRequestNews.DiskFull, "anna", _owner.Id), (_news[^1].News, _news[^1].AskedBy, Assert.Single(_news[^1].UserIds)));
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaRequestState.Waiting, MediaRequestProblem.NoSpace), (request.State, request.Problem));
        Assert.Equal(MediaAskOutcome.WaitsForSpace, await _requests.ApproveAsync(request.Id, CancellationToken.None));
        await _requests.LookAsync(CancellationToken.None);
        Assert.Empty(_apps.Sent);
        var disk = (await _requests.GetSettingsAsync(CancellationToken.None)).Disks[0];
        Assert.Equal((50_000_000_049, 50, true), (disk.FreeBytes, disk.ComingBytes, disk.IsNearlyFull));

        _requests.SaveSettings(new MediaRequestsOptions { KeepFreeGigabytes = 10 });
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal(MediaRequestState.OnItsWay, Assert.Single(await GetAsync(_anna)).State);
        Assert.Single(_apps.Sent);
    }

    [Fact]
    public async Task FullDisk_WithAskMeFirst_StillWaitsForTheOwner()
    {
        _apps.FreeBytes = 1;
        await AskAsync(_anna);
        _apps.FreeBytes = 900_000_000_000;
        _options.NeedsApproval = true;
        await _requests.LookAsync(CancellationToken.None);
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaRequestState.Waiting, MediaRequestProblem.None), (request.State, request.Problem));
        Assert.Equal(MediaAskOutcome.WaitsForAnswer, await _requests.RetryAsync(_anna.Id, Assert.Single(await GetAsync(_anna)).Id, CancellationToken.None));
        Assert.Empty(_apps.Sent);
    }

    [Fact]
    public async Task Decline_StopsItAndSaysWhy()
    {
        await AskAsync(_anna);
        await AskAsync(_ben);
        _apps.Download(1, _apps.Movies[0]["id"]!.GetValue<int>());
        var id = (await GetAsync(_owner))[0].Id;
        Assert.Equal(MediaRemoveResult.Removed, await _requests.DeclineAsync(_owner.Id, id, " Too big ", false, CancellationToken.None));
        Assert.Equal(MediaRemoveResult.NotFound, await _requests.DeclineAsync(_owner.Id, id, null, false, CancellationToken.None));
        Assert.EndsWith("?deleteFiles=false", _apps.Sent[^1].Path, StringComparison.Ordinal);
        Assert.Empty(_apps.Movies);
        Assert.Empty(_apps.Queue);
        Assert.Equal((MediaRequestNews.Declined, "Too big", 2), (_news[^1].News, _news[^1].Reason, _news[^1].UserIds.Count));
        Assert.Equal((MediaRequestState.Declined, "Too big"), (Assert.Single(await GetAsync(_anna)).State, Assert.Single(await GetAsync(_ben)).DeclineReason));

        // Asking again is allowed and replaces the old answer
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskAsync(_anna));
        Assert.Equal((MediaRequestState.OnItsWay, null), (Assert.Single(await GetAsync(_anna)).State, Assert.Single(await GetAsync(_anna)).DeclineReason));
    }

    [Fact]
    public async Task Cancel_StopsTheDownloadOnceNobodyWantsIt()
    {
        await AskAsync(_anna);
        await AskAsync(_ben);
        var film = _apps.Movies[0]["id"]!.GetValue<int>();
        _apps.Download(1, film);
        _apps.Download(2, 99);
        await CancelAsync(_anna);
        Assert.Single(_apps.Movies);
        Assert.Equal(2, _apps.Queue.Count);

        await CancelAsync(_ben);
        Assert.Empty(_apps.Movies);
        Assert.Equal(2, Assert.Single(_apps.Queue)["id"]!.GetValue<int>());
        Assert.Contains(_apps.Sent, i => i.Method == HttpMethod.Delete && i.Path == $"/api/v3/movie/{film}?deleteFiles=false");
        Assert.DoesNotContain(_apps.Sent, i => i.Path.Contains("deleteFiles=true", StringComparison.Ordinal));
        Assert.Empty(await GetAsync(_owner));
    }

    [Fact]
    public async Task Cancel_LeavesWhatTheOwnerPutThere()
    {
        // Known, but not looked for
        await AskAsync(_owner);
        var film = _apps.Movies[0];
        film["monitored"] = false;
        await CancelAsync(_owner);
        _apps.Movies.Add(film);
        _apps.Sent.Clear();

        await AskAsync(_anna);
        Assert.True(_apps.Movies[0]["monitored"]!.GetValue<bool>());
        Assert.Equal("MoviesSearch", _apps.Commands[^1]["name"]!.ToString());
        _apps.Download(1, film["id"]!.GetValue<int>());
        await CancelAsync(_anna);
        Assert.False(Assert.Single(_apps.Movies)["monitored"]!.GetValue<bool>());
        Assert.Empty(_apps.Queue);

        // Looked for by the owner anyway, so cancelling changes nothing
        _apps.Movies[0]["monitored"] = true;
        await AskAsync(_anna);
        _apps.Download(2, film["id"]!.GetValue<int>());
        _apps.Sent.Clear();
        await CancelAsync(_anna);
        Assert.True(Assert.Single(_apps.Movies)["monitored"]!.GetValue<bool>());
        Assert.Single(_apps.Queue);
        Assert.DoesNotContain(_apps.Sent, i => i.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Cancel_LeavesWhatSomebodyAddedAnew()
    {
        await AskAsync(_anna);
        _apps.Movies[0]["id"] = 500;
        _apps.Sent.Clear();
        await CancelAsync(_anna);
        Assert.Single(_apps.Movies);
        Assert.Empty(_apps.Sent);
    }

    [Fact]
    public async Task Cancel_NeverDeletesFilesUnlessTheOwnerSaysSo()
    {
        await AskShowAsync(_anna, 1);
        _apps.AddEpisodes();
        var show = AddShowToLibrary((1, 1));
        _apps.SetFiles(1, 1);
        var request = Assert.Single(await GetAsync(_owner));
        Assert.Equal((1, 3, true, show.Id), (request.EpisodesHere, request.EpisodesWanted, request.CanDeleteFiles, request.ItemId));
        Assert.False(Assert.Single(await GetAsync(_anna)).CanDeleteFiles);

        // Not for who asked, and not while somebody else wants it
        Assert.Equal(MediaRemoveResult.FilesAreNotOurs, await _requests.RemoveAsync(_anna.Id, request.Id, true, CancellationToken.None));
        await AskShowAsync(_ben, 2);
        Assert.False((await GetAsync(_owner))[0].CanDeleteFiles);
        Assert.Equal(MediaRemoveResult.FilesAreNotOurs, await _requests.RemoveAsync(_owner.Id, request.Id, true, CancellationToken.None));
        Assert.Equal(MediaRemoveResult.FilesAreNotOurs, await _requests.DeclineAsync(_owner.Id, request.Id, null, true, CancellationToken.None));
        Assert.Single(_apps.Series);
        await CancelAsync(_ben);

        Assert.Equal(MediaRemoveResult.Removed, await _requests.RemoveAsync(_owner.Id, request.Id, true, CancellationToken.None));
        Assert.EndsWith("?deleteFiles=true", _apps.Sent[^1].Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancel_NeverDeletesFilesThatWereHereBefore()
    {
        AddShowToLibrary((1, 1), (1, 2), (1, 3));
        Assert.Equal(MediaAskOutcome.AlreadyHere, await AskShowAsync(_anna, 1));
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskShowAsync(_anna, 2));
        _apps.AddEpisodes();
        AddShowToLibrary((1, 1), (1, 2), (1, 3), (2, 1));
        var request = Assert.Single(await GetAsync(_owner));
        Assert.Equal((1, false), (request.EpisodesHere, request.CanDeleteFiles));
        Assert.Equal(MediaRemoveResult.FilesAreNotOurs, await _requests.RemoveAsync(_owner.Id, request.Id, true, CancellationToken.None));
        Assert.Single(_apps.Series);
        Assert.Equal(MediaRemoveResult.Removed, await _requests.RemoveAsync(_owner.Id, request.Id, false, CancellationToken.None));
        Assert.EndsWith("?deleteFiles=false", _apps.Sent[^1].Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Series_OnlyGetsTheSeasonsWanted()
    {
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskShowAsync(_anna, 1, 3));
        Assert.Equal("""["none",true,true]""", Pick(Assert.Single(_apps.Sent).Body, "monitorNewItems", "addOptions.searchForMissingEpisodes", "addOptions.ignoreEpisodesWithFiles"));
        Assert.Equal("1,3", _apps.GetWatched());
        Assert.Equal([1, 3], Assert.Single(await GetAsync(_anna)).Seasons);

        // Another season is another request, and what is asked for already is not asked for again
        _apps.AddEpisodes();
        await AskShowAsync(_anna, 1, 2);
        Assert.Equal("1,2,3", _apps.GetWatched());
        Assert.Equal([2], (await GetAsync(_anna))[0].Seasons);
        Assert.Equal("""["SeasonSearch",2]""", Pick(Assert.Single(_apps.Commands), "name", "seasonNumber"));

        // Ben wants two of them, so cancelling both of anna's only drops the one left
        await AskShowAsync(_ben, 2, 3);
        var show = _apps.Series[0]["id"]!.GetValue<int>();
        _apps.Download(1, show, 1);
        _apps.Download(2, show, 2);
        foreach (var request in await GetAsync(_anna))
        {
            await _requests.RemoveAsync(_anna.Id, request.Id, false, CancellationToken.None);
        }

        Assert.Equal("2,3", _apps.GetWatched());
        Assert.Equal(2, Assert.Single(_apps.Queue)["id"]!.GetValue<int>());
        await CancelAsync(_ben);
        Assert.Empty(_apps.Series);
        Assert.Empty(_apps.Queue);
    }

    [Fact]
    public async Task Series_OfTheOwner_GetsBackToHowItWas()
    {
        _apps.AddShow(1);
        _apps.AddEpisodes();
        await AskShowAsync(_anna, 1, 2);
        Assert.Equal("1,2", _apps.GetWatched());
        await CancelAsync(_anna);
        Assert.Equal("1", _apps.GetWatched());
        Assert.True(_apps.Series[0]["monitored"]!.GetValue<bool>());

        // One that was turned off: its marks must not bring all seasons in, and are there again afterwards
        _apps.Series[0]["monitored"] = false;
        _apps.Series[0]["seasons"]![3]!["monitored"] = true;
        await AskShowAsync(_anna, 2);
        Assert.Equal("2", _apps.GetWatched());
        await CancelAsync(_anna);
        Assert.Equal(("1,3", false), (_apps.GetWatched(), _apps.Series[0]["monitored"]!.GetValue<bool>()));

        // A season the owner turned on in the meantime is wanted by them
        _apps.Series.Clear();
        await AskShowAsync(_anna, 1);
        _apps.Series[0]["seasons"]![2]!["monitored"] = true;
        await CancelAsync(_anna);
        Assert.Equal("2", _apps.GetWatched());
    }

    [Fact]
    public async Task NewEpisodes_ComeWithTheRunningSeason()
    {
        AddShowToLibrary((1, 1), (1, 2), (1, 3));
        Assert.Equal(MediaAskOutcome.OnItsWay, await _requests.AskAsync(_anna.Id, new MediaAsk(MediaRequestKind.Series, Show, [1], true, false), CancellationToken.None));
        Assert.Equal(("3", "all"), (_apps.GetWatched(), _apps.Series[0]["monitorNewItems"]!.ToString()));
        _apps.AddEpisodes();
        Assert.True((await _requests.GetSeasonsAsync(_anna.Id, Show, CancellationToken.None))!.WantsNewEpisodes);

        // The last episode is not out yet, and who gets it anyway doesn't wait for it
        AddShowToLibrary((3, 1), (3, 2));
        _apps.SetFiles(3, 1, 2);
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal(MediaRequestState.Arrived, Assert.Single(await GetAsync(_anna)).State);

        // Until they no longer want it
        await CancelAsync(_anna);
        Assert.Empty(_apps.Series);
    }

    [Fact]
    public async Task Series_ArrivesOnlyWhenAllOfItIsHere()
    {
        await AskShowAsync(_anna, 1);
        _apps.AddEpisodes();
        _news.Clear();
        await _requests.LookAsync(CancellationToken.None);
        Assert.Empty(_news);

        // Episodes come in one by one: nobody hears of each of them
        AddShowToLibrary((1, 1));
        _apps.SetFiles(1, 1);
        _apps.Download(1, _apps.Series[0]["id"]!.GetValue<int>(), 1);
        await LookAgainAsync();
        Assert.Empty(_news);
        _apps.Queue.Clear();
        await LookAgainAsync();
        Assert.Equal((MediaRequestNews.PartlyHere, 1, 3, _anna.Id), (_news[^1].News, _news[^1].EpisodesHere, _news[^1].EpisodesWanted, Assert.Single(_news[^1].UserIds)));
        Assert.Equal(MediaRequestState.OnItsWay, Assert.Single(await GetAsync(_anna)).State);
        await LookAgainAsync();
        Assert.Single(_news);

        AddShowToLibrary((1, 1), (1, 2), (1, 3));
        await LookAgainAsync();
        Assert.Equal((MediaRequestNews.Here, 2), (_news[^1].News, _news.Count));
        Assert.Equal(MediaRequestState.Arrived, Assert.Single(await GetAsync(_anna)).State);
        await LookAgainAsync();
        Assert.Equal(2, _news.Count);
    }

    [Fact]
    public async Task Series_TellsOfEachWholeSeason_WhileTheNextOneDownloads()
    {
        await AskShowAsync(_anna, 1, 2);
        _apps.AddEpisodes();
        _apps.Download(1, _apps.Series[0]["id"]!.GetValue<int>(), 2);
        AddShowToLibrary((1, 1), (1, 2));
        _apps.SetFiles(1, 1, 2);
        _news.Clear();
        await LookAgainAsync();
        Assert.Empty(_news);

        AddShowToLibrary((1, 1), (1, 2), (1, 3));
        _apps.SetFiles(1, 3);
        await LookAgainAsync();
        Assert.Equal((MediaRequestNews.PartlyHere, 3, 6), (Assert.Single(_news).News, _news[0].EpisodesHere, _news[0].EpisodesWanted));

        // The next season is not worth a word before it is whole
        AddShowToLibrary((1, 1), (1, 2), (1, 3), (2, 1));
        _apps.SetFiles(2, 1);
        await LookAgainAsync();
        Assert.Single(_news);
    }

    [Fact]
    public async Task Series_TellsWhatIsHere_WhenTheRestIsStuck()
    {
        await AskShowAsync(_anna, 1);
        _apps.AddEpisodes();
        _apps.Download(1, _apps.Series[0]["id"]!.GetValue<int>(), 1, "warning", health: "warning", message: "The download is stalled");
        AddShowToLibrary((1, 1), (1, 2));
        _apps.SetFiles(1, 1, 2);
        _news.Clear();
        await LookAgainAsync();
        Assert.Equal((2, 3), (Assert.Single(_news, i => i.News == MediaRequestNews.PartlyHere).EpisodesHere, _news.First(i => i.News == MediaRequestNews.PartlyHere).EpisodesWanted));
        await LookAgainAsync();
        Assert.Single(_news, i => i.News == MediaRequestNews.PartlyHere);
    }

    [Fact]
    public async Task Seasons_SayWhatIsHere()
    {
        AddShowToLibrary((1, 1), (1, 2), (1, 3), (2, 1));
        await AskShowAsync(_anna, 3);
        var seasons = (await _requests.GetSeasonsAsync(_anna.Id, Show, CancellationToken.None))!.Seasons;
        Assert.Equal([(1, 3, 3, MediaRequestState.Arrived), (2, 3, 1, MediaRequestState.None), (3, 3, 0, MediaRequestState.OnItsWay)], seasons.Select(i => (i.Number, i.EpisodeCount, i.EpisodesHere, i.State)));

        // A series with something missing can still be found
        Assert.Contains((await _requests.SearchAsync(_ben.Id, "severance", CancellationToken.None)).Items, i => i is { ExternalId: Show, SeasonsHere: 2, SeasonCount: 3 });
        AddShowToLibrary((1, 1), (2, 1), (3, 1));
        Assert.DoesNotContain((await _requests.SearchAsync(_ben.Id, "severance", CancellationToken.None)).Items, i => i.ExternalId == Show);
    }

    [Fact]
    public async Task Cancel_WhileSearching_LeavesNoDownloadBehind()
    {
        await AskAsync(_anna);
        _apps.LooksUntilFound = 3;
        var request = (await _requests.GetAsync(_anna.Id, CancellationToken.None)).Items[0];
        Assert.Equal(MediaRemoveResult.Removed, await _requests.RemoveAsync(_anna.Id, request.Id, false, CancellationToken.None));
        Assert.Empty(_apps.Queue);
        Assert.Empty(_apps.Movies);
        Assert.StartsWith("/api/v3/queue/bulk", _apps.Sent[^2].Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Friends_SeeWhatTheyWaitFor()
    {
        _friendsOfBen.Add(_anna.Id);
        await AskAsync(_anna);
        var hers = Assert.Single(await GetAsync(_ben));
        Assert.Equal((_anna.Id, "anna", MediaRequestState.OnItsWay, false), (hers.UserId, hers.UserName, hers.State, hers.CanDeleteFiles));
        var found = (await _requests.SearchAsync(_ben.Id, "metropolis", CancellationToken.None)).Items.First(i => i.ExternalId == Film);
        Assert.Equal((MediaRequestState.None, true), (found.State, found.IsComing));
        Assert.Equal(["anna"], found.AskedBy);

        // Seeing it does not mean deciding about it
        Assert.Equal(MediaRemoveResult.NotFound, await _requests.RemoveAsync(_ben.Id, hers.Id, false, CancellationToken.None));
        Assert.Equal(MediaAskOutcome.NotFound, await _requests.RetryAsync(_ben.Id, hers.Id, CancellationToken.None));
        Assert.False(await _requests.SetHiddenAsync(_ben.Id, hers.Id, true));

        // Me too: both are told once it is here
        Assert.Equal(MediaAskOutcome.OnItsWay, await AskAsync(_ben));
        Assert.Equal(2, (await GetAsync(_ben)).Count);
        _news.Clear();
        AddFilmToLibrary();
        await LookAgainAsync();
        var news = Assert.Single(_news);
        Assert.Equal(MediaRequestNews.Here, news.News);
        Assert.Equal(new[] { _anna.Id, _ben.Id }.Order(), news.UserIds.Order());

        // What has arrived is in the library, so only your own is left on the list
        Assert.Equal(_ben.Id, Assert.Single(await GetAsync(_ben)).UserId);
    }

    [Fact]
    public async Task Hidden_StaysASecret()
    {
        // Nobody else than friends
        await AskAsync(_anna);
        Assert.Empty(await GetAsync(_ben));

        _friendsOfBen.Add(_anna.Id);
        var id = Assert.Single(await GetAsync(_anna)).Id;
        Assert.True(await _requests.SetHiddenAsync(_anna.Id, id, true));
        Assert.True(Assert.Single(await GetAsync(_anna)).IsHidden);
        Assert.Empty(await GetAsync(_ben));

        // Not even that it is on its way, although Radarr says so
        var found = (await _requests.SearchAsync(_ben.Id, "metropolis", CancellationToken.None)).Items.First(i => i.ExternalId == Film);
        Assert.Equal((MediaRequestState.None, false, null), (found.State, found.IsComing, found.Progress));
        Assert.Empty(found.AskedBy);
        Assert.Equal(["anna"], (await _requests.SearchAsync(_owner.Id, "metropolis", CancellationToken.None)).Items.First(i => i.ExternalId == Film).AskedBy);

        // A series somebody hid from friends in their statistics is hidden here too
        var show = AddShowToLibrary((1, 1));
        await AskShowAsync(_anna, 2);
        Assert.Single(await GetAsync(_ben));
        using (var context = CreateDbContext())
        {
            context.HiddenTitles.Add(new HiddenTitle { UserId = _anna.Id, ItemId = show.Id });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Empty(await GetAsync(_ben));
    }

    [Fact]
    public async Task Discover_MarksWhatIsKnown()
    {
        var soon = DateTime.UtcNow.AddDays(30);
        var filter = new MediaDiscoverFilter(18, YearFrom: 1920, Rating: 7);
        _catalog
            .Setup(m => m.DiscoverAsync(MediaRequestKind.Movie, MediaDiscoverList.Popular, filter, 2, "cs", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CatalogPage([new CatalogMedia(Film, Film, "Metropolis", " ", "https://image.tmdb.org/a.jpg", new DateTime(1927, 1, 10), 8.1), new CatalogMedia(2, 2, "Soon", "Text", null, soon)], true, [new MediaGenreDto(18, "Drama")]));
        _friendsOfBen.Add(_anna.Id);
        await AskAsync(_anna);

        var page = await _requests.DiscoverAsync(_ben.Id, MediaRequestKind.Movie, MediaDiscoverList.Popular, filter, 2, "cs-CZ", CancellationToken.None);
        Assert.True(page is { HasMore: true, IsAnswering: true });
        Assert.Equal([(Film, 1927, true, "anna", null), (2, soon.Year, false, string.Empty, soon)], page.Items.Select(i => (i.ExternalId, i.Year!.Value, i.IsComing, string.Join(',', i.AskedBy), i.DateOut)));
        Assert.Null(page.Items[0].Overview);
        Assert.Equal([8.1, null], page.Items.Select(i => i.Rating));

        AddFilmToLibrary();
        page = await _requests.DiscoverAsync(_ben.Id, MediaRequestKind.Movie, MediaDiscoverList.Popular, filter, 2, "cs", CancellationToken.None);
        Assert.Equal(2, Assert.Single(page.Items).ExternalId);

        // Nothing is shown when TMDB is silent, and it says so
        page = await _requests.DiscoverAsync(_ben.Id, MediaRequestKind.Movie, MediaDiscoverList.New, new(), 1, "?", CancellationToken.None);
        Assert.False(page.IsAnswering);
        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task Lists_GetWhatTurnedUp()
    {
        IReadOnlyDictionary<(MediaRequestKind Kind, int ExternalId), Guid>? here = null;
        _lists
            .Setup(m => m.FillWishesAsync(It.IsAny<Func<IReadOnlyList<(MediaRequestKind Kind, int ExternalId)>, IReadOnlyDictionary<(MediaRequestKind Kind, int ExternalId), Guid>>>()))
            .Callback((Func<IReadOnlyList<(MediaRequestKind Kind, int ExternalId)>, IReadOnlyDictionary<(MediaRequestKind Kind, int ExternalId), Guid>> find) => here = find([(MediaRequestKind.Movie, Film), (MediaRequestKind.Series, Show)]))
            .Returns(Task.CompletedTask);
        Assert.Equal(("Metropolis", null), (await _requests.FindAsync(MediaRequestKind.Movie, Film, CancellationToken.None)) is { } title ? (title.Title, title.ItemId) : default);
        Assert.Equal("A city.", (await _requests.FindAsync(MediaRequestKind.Movie, Film, CancellationToken.None))!.Overview);
        Assert.Null(await _requests.FindAsync(MediaRequestKind.Movie, 12345, CancellationToken.None));

        var film = AddFilmToLibrary();
        await LookAgainAsync();
        Assert.Equal(film.Id, Assert.Single(here!).Value);
        Assert.Equal(film.Id, (await _requests.FindAsync(MediaRequestKind.Movie, Film, CancellationToken.None))!.ItemId);
    }

    [Fact]
    public async Task Search_LeavesOutWhatIsHere()
    {
        var found = await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None);
        Assert.Equal([Film, 2, Show], found.Items.Select(i => i.ExternalId));
        Assert.Equal("https://image.tmdb.org/t/p/w342/a.jpg", found.Items[0].PosterUrl);
        Assert.Equal("https://artworks.thetvdb.com/banners/v4/series/1/posters/b_t.jpg", found.Items[2].PosterUrl);
        Assert.Equal(3, found.Items[2].SeasonCount);

        AddFilmToLibrary();
        found = await _requests.SearchAsync(_anna.Id, "metropolis", CancellationToken.None);
        Assert.Equal([2, Show], found.Items.Select(i => i.ExternalId));
        Assert.Equal(MediaAskOutcome.AlreadyHere, await AskAsync(_anna));
        Assert.Empty(_apps.Sent);
    }

    [Fact]
    public async Task Arrival_IsToldToEverybodyWhoAsked()
    {
        await AskAsync(_anna);
        await AskAsync(_ben);
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal(MediaRequestState.OnItsWay, Assert.Single(await GetAsync(_anna)).State);

        var film = AddFilmToLibrary();
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal((MediaRequestNews.Here, 2, film.Id), (_news[^1].News, _news[^1].UserIds.Count, _news[^1].ItemId));
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaRequestState.Arrived, film.Id, true), (request.State, request.ItemId, request.IsNews));

        // Told once only, and taking it off the list leaves the film alone
        var count = _news.Count;
        await _requests.LookAsync(CancellationToken.None);
        Assert.Equal(count, _news.Count);
        _apps.Sent.Clear();
        await CancelAsync(_anna);
        Assert.Empty(_apps.Sent);
    }

    [Theory]
    [InlineData("queued", "downloading", "ok", null, MediaRequestStep.Queued, MediaRequestProblem.None)]
    [InlineData("downloading", "downloading", "ok", null, MediaRequestStep.Downloading, MediaRequestProblem.None)]
    [InlineData("completed", "importPending", "ok", null, MediaRequestStep.Importing, MediaRequestProblem.None)]
    [InlineData("completed", "importPending", "warning", "Not enough free space (9.0 GB) to import", MediaRequestStep.Importing, MediaRequestProblem.NoSpace)]
    [InlineData("completed", "importBlocked", "warning", "No files found are eligible for import", MediaRequestStep.Importing, MediaRequestProblem.ImportFailed)]
    [InlineData("failed", "failedPending", "warning", "Aborted", MediaRequestStep.Downloading, MediaRequestProblem.DownloadFailed)]
    [InlineData("paused", "downloading", "ok", null, MediaRequestStep.Downloading, MediaRequestProblem.Paused)]
    [InlineData("warning", "downloading", "warning", "The download is stalled", MediaRequestStep.Downloading, MediaRequestProblem.Stalled)]
    [InlineData("downloadClientUnavailable", "downloading", "ok", null, MediaRequestStep.Downloading, MediaRequestProblem.DownloaderNotAnswering)]
    public async Task Progress_SaysWhatHappens(string status, string state, string health, string? message, MediaRequestStep step, MediaRequestProblem problem)
    {
        await AskAsync(_anna);
        _apps.Download(1, _apps.Movies[0]["id"]!.GetValue<int>(), null, status, state, health, message);
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((step, problem, null), (request.Step, request.Problem, request.ProblemDetail));
        Assert.Equal((step == MediaRequestStep.Downloading ? 75 : null, step == MediaRequestStep.Downloading && problem == MediaRequestProblem.None ? 12 : null), (request.Progress, request.MinutesLeft));

        // What the app itself says is for the owner
        Assert.Equal(problem == MediaRequestProblem.None ? null : message, Assert.Single(await GetAsync(_owner)).ProblemDetail);
    }

    [Fact]
    public async Task Stuck_IsToldOnceAndCanBeTriedAgain()
    {
        await AskAsync(_anna);
        await _requests.LookAsync(CancellationToken.None);
        _news.Clear();
        SetSearched(DateTime.UtcNow.AddHours(-1));
        await LookAgainAsync();
        await LookAgainAsync();
        Assert.Equal([(MediaRequestNews.Stuck, MediaRequestProblem.NothingFound, null), (MediaRequestNews.Stuck, MediaRequestProblem.NothingFound, "anna")], _news.Select(i => (i.News, i.Problem, i.AskedBy)));
        var id = Assert.Single(await GetAsync(_anna)).Id;
        Assert.Equal(MediaRequestProblem.NothingFound, Assert.Single(await GetAsync(_anna)).Problem);

        Assert.Equal(MediaAskOutcome.OnItsWay, await _requests.RetryAsync(_anna.Id, id, CancellationToken.None));
        Assert.Equal("MoviesSearch", Assert.Single(_apps.Commands)["name"]!.ToString());
        Assert.Equal(MediaRequestProblem.None, Assert.Single(await GetAsync(_anna)).Problem);

        // Not again and again
        await _requests.RetryAsync(_anna.Id, id, CancellationToken.None);
        Assert.Single(_apps.Commands);

        // A broken download makes room for another one
        SetSearched(DateTime.UtcNow.AddHours(-1));
        _apps.Download(1, _apps.Movies[0]["id"]!.GetValue<int>(), null, "failed", "failedPending", "warning", "Aborted");
        await _requests.RetryAsync(_anna.Id, id, CancellationToken.None);
        Assert.Empty(_apps.Queue);
        Assert.Contains("blocklist=true", _apps.Sent[^1].Path, StringComparison.Ordinal);

        // A download that failed and was thrown away is not "nothing found"
        SetSearched(DateTime.UtcNow.AddHours(-1));
        _apps.History.Add(new JsonObject { ["eventType"] = "downloadFailed", ["date"] = DateTime.UtcNow.AddMinutes(-30).ToString("O"), ["data"] = new JsonObject { ["message"] = "Aborted" } });
        Assert.Equal(MediaRequestProblem.DownloadFailed, Assert.Single(await GetAsync(_anna)).Problem);

        // That one says nothing about what was looked for after it
        SetSearched(DateTime.UtcNow.AddMinutes(-20));
        Assert.Equal(MediaRequestProblem.NothingFound, Assert.Single(await GetAsync(_anna)).Problem);

        // Taken out by hand
        _apps.Movies.Clear();
        SetSearched(DateTime.UtcNow.AddHours(-1));
        await _requests.RetryAsync(_anna.Id, id, CancellationToken.None);
        Assert.Single(_apps.Movies);
    }

    [Fact]
    public async Task Quality_IsWhatSomebodyChose()
    {
        Assert.Equal(MediaAskOutcome.OnItsWay, await _requests.AskAsync(_anna.Id, new MediaAsk(MediaRequestKind.Movie, Film, Quality: MediaQuality.FullHd, SubtitleLanguages: ["cs", "../x", "cs"]), CancellationToken.None));
        Assert.Equal("PipFlick: Full HD", GetProfile());
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaQuality.FullHd, false), (request.Quality, request.IsReplacement));
        Assert.Equal(["cs"], request.SubtitleLanguages);

        // Whoever asks after that waits for the same one
        await _requests.AskAsync(_ben.Id, new MediaAsk(MediaRequestKind.Movie, Film, Quality: MediaQuality.Hd), CancellationToken.None);
        Assert.Equal("PipFlick: Full HD", GetProfile());
        Assert.Equal(MediaQuality.FullHd, Assert.Single(await GetAsync(_ben)).Quality);
    }

    [Fact]
    public async Task Quality_NobodyMayChoose_IsTheUsualOne()
    {
        _options.UsualQuality = MediaQuality.Hd;
        await _requests.AskAsync(_anna.Id, new MediaAsk(MediaRequestKind.Movie, Film, Quality: MediaQuality.Uhd), CancellationToken.None);
        Assert.Equal("PipFlick: HD", GetProfile());
        Assert.Equal(MediaAskOutcome.NotFound, await ChangeAsync(_anna, MediaQuality.Uhd));
        var offer = await _requests.GetQualitiesAsync(_anna.Id, MediaRequestKind.Movie, Film, CancellationToken.None);
        Assert.Equal([MediaQuality.Hd, MediaQuality.FullHd], offer.Qualities.Select(i => i.Quality));
        Assert.Equal((MediaQuality.Hd, MediaQuality.Hd, true), (offer.Usual, offer.Current, offer.CanChange));
        Assert.False((await _requests.GetQualitiesAsync(_ben.Id, MediaRequestKind.Movie, Film, CancellationToken.None)).CanChange);
    }

    [Fact]
    public async Task ChangeQuality_StartsAnewForEverybodyWhoWaits()
    {
        _options.UsualQuality = MediaQuality.Hd;
        await AskAsync(_anna);
        await AskAsync(_ben);
        _apps.Download(1, _apps.Movies[0]["id"]!.GetValue<int>());
        _apps.Queue[0]["quality"] = FakeApps.Quality(720);
        _news.Clear();
        _apps.Commands.Clear();
        Assert.Equal(MediaAskOutcome.OnItsWay, await ChangeAsync(_anna, MediaQuality.FullHd));
        Assert.Equal("PipFlick: Full HD", GetProfile());
        Assert.Empty(_apps.Queue);
        Assert.Equal("MoviesSearch", Assert.Single(_apps.Commands)["name"]!.ToString());
        Assert.Equal(MediaQuality.FullHd, Assert.Single(await GetAsync(_ben)).Quality);
        var news = Assert.Single(_news);
        Assert.Equal((MediaRequestNews.QualityChanged, MediaQuality.FullHd, "anna"), (news.News, news.Quality, news.AskedBy));
        Assert.Equal([_ben.Id], news.UserIds);

        // Choosing the same again does not begin anew
        Assert.Equal(MediaAskOutcome.OnItsWay, await ChangeAsync(_ben, MediaQuality.FullHd));
        Assert.Single(_apps.Commands);
    }

    [Fact]
    public async Task Quality_OfASeriesOnItsWay_StaysForTheNextSeason()
    {
        await _requests.AskAsync(_anna.Id, new MediaAsk(MediaRequestKind.Series, Show, [1], Quality: MediaQuality.FullHd), CancellationToken.None);
        _apps.AddEpisodes();
        _apps.Download(1, _apps.Series[0]["id"]!.GetValue<int>(), 1);
        _apps.Queue[0]["quality"] = FakeApps.Quality(1080);
        await _requests.AskAsync(_ben.Id, new MediaAsk(MediaRequestKind.Series, Show, [2], Quality: MediaQuality.Hd), CancellationToken.None);
        Assert.Single(_apps.Queue);
        Assert.Equal(MediaQuality.FullHd, (await GetAsync(_ben)).Single(i => i.UserId.Equals(_ben.Id)).Quality);

        // Whoever changes it is told that everything on its way begins anew
        Assert.Equal(MediaAskOutcome.OnItsWay, await _requests.ChangeQualityAsync(_ben.Id, MediaRequestKind.Series, Show, MediaQuality.Hd, CancellationToken.None));
        Assert.Empty(_apps.Queue);
        Assert.Contains(_apps.Commands, i => i["name"]!.ToString() == "SeasonSearch" && i["seasonNumber"]!.GetValue<int>() == 1);
    }

    [Fact]
    public async Task ChangeQuality_IsNotForThoseWhoDoNotWait()
    {
        await AskAsync(_anna);
        _apps.Sent.Clear();
        Assert.Equal(MediaAskOutcome.NotFound, await ChangeAsync(_ben, MediaQuality.FullHd));
        Assert.Empty(_apps.Sent);
    }

    [Fact]
    public async Task ChangeQuality_OfAFilmThatIsHere_KeepsItUntilTheBetterOneCame()
    {
        await AskAsync(_anna);
        SetFile(720);
        AddFilmToLibrary();
        await LookAgainAsync();
        Assert.Equal(MediaRequestState.Arrived, Assert.Single(await GetAsync(_anna)).State);
        _news.Clear();

        // The player makes the picture smaller by itself
        Assert.Equal(MediaAskOutcome.AlreadyHere, await ChangeAsync(_ben, MediaQuality.Hd));
        Assert.Equal(MediaAskOutcome.OnItsWay, await ChangeAsync(_ben, MediaQuality.FullHd));
        Assert.DoesNotContain(_apps.Sent, i => i.Method == HttpMethod.Delete);
        var request = Assert.Single(await GetAsync(_ben));
        Assert.Equal((MediaRequestState.OnItsWay, MediaRequestStep.Searching, true), (request.State, request.Step, request.IsReplacement));
        Assert.NotNull(request.ItemId);
        await LookAgainAsync();
        Assert.Equal(MediaRequestState.OnItsWay, Assert.Single(await GetAsync(_ben)).State);

        SetFile(1080);
        await LookAgainAsync();
        Assert.Equal(MediaRequestState.Arrived, Assert.Single(await GetAsync(_ben)).State);
        Assert.Contains(_news, i => i.News == MediaRequestNews.Here && i.UserIds.Contains(_ben.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangeQuality_WhoeverHidesIt_IsNotNamed(bool isHidden)
    {
        _options.UsualQuality = MediaQuality.Hd;
        await AskAsync(_ben);
        await _requests.AskAsync(_anna.Id, new MediaAsk(MediaRequestKind.Movie, Film, null, false, isHidden), CancellationToken.None);
        _news.Clear();
        await ChangeAsync(_anna, MediaQuality.FullHd);
        Assert.Equal(isHidden ? null : "anna", Assert.Single(_news).AskedBy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StopReplacing_KeepsTheFilmThatIsHere(bool isOurs)
    {
        if (isOurs)
        {
            await AskAsync(_anna);
        }
        else
        {
            await AskAsync(_anna);
            await ForgetDownloadsAsync();
        }

        SetFile(720);
        AddFilmToLibrary();
        await LookAgainAsync();
        Assert.Equal(MediaAskOutcome.OnItsWay, await ChangeAsync(_ben, MediaQuality.FullHd));
        _apps.Download(1, _apps.Movies[0]["id"]!.GetValue<int>());
        var request = Assert.Single(await GetAsync(_ben), i => i.UserId.Equals(_ben.Id));
        Assert.True(request.IsReplacement);

        await CancelAsync(_ben);
        Assert.True(Assert.Single(_apps.Movies)["hasFile"]!.GetValue<bool>());
        Assert.Equal("PipFlick: HD", GetProfile());
        Assert.Empty(_apps.Queue);
        Assert.DoesNotContain(_apps.Sent, i => i.Method == HttpMethod.Delete && i.Path.Contains("/movie/", StringComparison.Ordinal));
        Assert.DoesNotContain(await GetAsync(_ben), i => i.UserId.Equals(_ben.Id));

        // It can still be wanted sharper later
        Assert.Equal(MediaAskOutcome.OnItsWay, await ChangeAsync(_ben, MediaQuality.FullHd));
    }

    [Fact]
    public async Task Subtitles_OfEverybodyWhoAsked_ComeWithTheFilm()
    {
        List<string> looked = [];
        var isReady = false;
        _subtitles.Setup(m => m.AddLanguagesAsync(MediaRequestKind.Movie, Film, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .Callback((MediaRequestKind _, int _, IReadOnlyCollection<string> languages, CancellationToken _) => looked.Add(string.Join(',', languages)))
            .ReturnsAsync(() => isReady);
        _ben.SubtitleLanguagePreference = "cs";
        await AskAsync(_ben);
        await _requests.AskAsync(_anna.Id, new MediaAsk(MediaRequestKind.Movie, Film, SubtitleLanguages: ["es", "en", "not a language!"]), CancellationToken.None);
        await _requests.AskAsync(_owner.Id, new MediaAsk(MediaRequestKind.Movie, Film, SubtitleLanguages: []), CancellationToken.None);
        Assert.Equal(["cs", "en"], Assert.Single(await GetAsync(_ben), i => i.UserId.Equals(_ben.Id)).SubtitleLanguages);
        Assert.Empty(Assert.Single(await GetAsync(_owner), i => i.UserId.Equals(_owner.Id)).SubtitleLanguages);

        await _requests.AddSubtitlesAsync(CancellationToken.None);
        Assert.Empty(looked);

        AddFilmToLibrary();
        await LookAgainAsync();
        await _requests.AddSubtitlesAsync(CancellationToken.None);
        isReady = true;
        await _requests.AddSubtitlesAsync(CancellationToken.None);
        await _requests.AddSubtitlesAsync(CancellationToken.None);
        Assert.Equal(["cs,en,es", "cs,en,es"], looked);

        // The better file needs its own, and Bazarr is told twice, because it forgets the film meanwhile
        looked.Clear();
        SetFile(720);
        await ChangeAsync(_ben, MediaQuality.FullHd);
        SetFile(1080);
        await LookAgainAsync();
        for (var i = 0; i < 4; i++)
        {
            await _requests.AddSubtitlesAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromMinutes(3));
        }

        Assert.Equal(["cs,en,es", "cs,en,es"], looked);
    }

    [Fact]
    public async Task NothingFound_OffersWhatThereIs()
    {
        _options.UsualQuality = MediaQuality.Hd;
        await AskAsync(_anna);
        SetSearched(DateTime.UtcNow.AddHours(-1));
        _apps.AddCopy("Metropolis.1927.2160p", 2160, 40, 9, "WEBDL-2160p is not wanted in profile");
        _apps.AddCopy("Metropolis.1927.1080p.Dead", 1080, 3, 0, "WEBDL-1080p is not wanted in profile");
        _apps.AddCopy("Metropolis.1927.1080p.Big", 1080, 9, 5, "WEBDL-1080p is not wanted in profile", "9 GB is larger than maximum allowed 5 GB");
        _apps.AddCopy("Metropolis.1927.1080p", 1080, 4, 5, "WEBDL-1080p is not wanted in profile");
        _requests.Forget();
        await _requests.LookForOthersAsync(CancellationToken.None);
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaRequestProblem.NothingFound, MediaQuality.FullHd, 4_000_000_000), (request.Problem, request.OtherQuality, request.OtherSize));

        // The search sites are not asked every minute
        await _requests.LookForOthersAsync(CancellationToken.None);
        Assert.Equal(1, _apps.CopySearches);
        Assert.Equal(MediaAskOutcome.OnItsWay, await ChangeAsync(_anna, MediaQuality.FullHd));
        Assert.Null(Assert.Single(await GetAsync(_anna)).OtherQuality);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlowDownload_MakesRoomForAnotherCopy_IfThereIsOne(bool isThereAnother)
    {
        await AskAsync(_anna);
        _apps.Download(1, _apps.Movies[0]["id"]!.GetValue<int>());
        _apps.Queue[0]["title"] = "Metropolis.1927.720p";
        _apps.AddCopy("Metropolis.1927.720p", 720, 2, 1, "Release in queue already meets cutoff");
        if (isThereAnother)
        {
            _apps.AddCopy("Metropolis.1927.720p.Other", 720, 2, 30, "Release in queue already meets cutoff");
        }

        for (var minute = 0; minute < 6; minute++)
        {
            _requests.Forget();
            await GetAsync(_anna);
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal(MediaRequestProblem.Slow, request.Problem);
        Assert.NotNull(request.DateNextTry);
        await _requests.LookForOthersAsync(CancellationToken.None);
        Assert.Equal(0, _apps.CopySearches);

        _clock.Advance(TimeSpan.FromMinutes(20));
        await _requests.LookForOthersAsync(CancellationToken.None);
        Assert.Equal(1, _apps.CopySearches);
        Assert.Equal(isThereAnother ? 0 : 1, _apps.Queue.Count);
        _requests.Forget();
        request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((isThereAnother ? MediaRequestProblem.None : MediaRequestProblem.Slow, null), (request.Problem, request.DateNextTry));
    }

    [Fact]
    public async Task DownloadedIntoAnotherFolder_IsToldAfterAWhile_AndNothingIsDownloadedAgain()
    {
        await AskAsync(_anna);
        await _requests.LookAsync(CancellationToken.None);
        _news.Clear();
        _apps.Sent.Clear();
        SetSearched(DateTime.UtcNow.AddHours(-1));
        _apps.Movies[0]["hasFile"] = true;
        _apps.Movies[0]["path"] = "/films/Metropolis (1927)";
        await LookAgainAsync();
        Assert.Empty(_news);
        Assert.Equal(MediaRequestProblem.None, Assert.Single(await GetAsync(_anna)).Problem);

        // Looking through the library can take a while, but not that long
        _clock.Advance(TimeSpan.FromMinutes(11));
        await LookAgainAsync();
        await LookAgainAsync();
        Assert.Equal([MediaRequestProblem.NotInLibrary, MediaRequestProblem.NotInLibrary], _news.Select(i => i.Problem));
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal(MediaRequestProblem.NotInLibrary, request.Problem);

        // Trying again gives the folder another chance and searches for nothing
        Assert.Equal(MediaAskOutcome.OnItsWay, await _requests.RetryAsync(_anna.Id, request.Id, CancellationToken.None));
        Assert.Equal(MediaRequestProblem.None, Assert.Single(await GetAsync(_anna)).Problem);
        Assert.DoesNotContain(_apps.Commands, i => i["name"]!.ToString() == "MoviesSearch");
        Assert.Empty(_apps.Sent);

        AddFilmToLibrary().Path = "/media/movies/Metropolis (1927)/Metropolis.mkv";
        await LookAgainAsync();
        Assert.Equal(MediaRequestState.Arrived, Assert.Single(await GetAsync(_anna)).State);

        // Deleted and wanted again: the new file is not taken for the one from before
        _library.Clear();
        _clock.Advance(TimeSpan.FromMinutes(11));
        await AskAsync(_anna);
        await LookAgainAsync();
        Assert.Equal(MediaRequestProblem.None, Assert.Single(await GetAsync(_anna)).Problem);
    }

    [Fact]
    public async Task Status_SaysWhenItIsNotOutYetOrNobodyAnswers()
    {
        _apps.IsFilmOut = false;
        await AskAsync(_anna);
        Assert.Null(Assert.Single(await GetAsync(_anna)).DateOut);

        // Long before a film can be had there is only the date of the cinemas
        _apps.Movies[0]["inCinemas"] = "2030-02-03T00:00:00Z";
        var request = Assert.Single(await GetAsync(_anna));
        Assert.Equal((MediaRequestStep.NotOutYet, new DateTime(2030, 2, 3)), (request.Step, request.DateOut));
        _apps.Movies[0]["digitalRelease"] = "2030-05-06T00:00:00Z";
        Assert.Equal(new DateTime(2030, 5, 6), Assert.Single(await GetAsync(_anna)).DateOut);

        // It is in the cinemas, and nobody knows when it can be had
        _apps.Movies[0].Remove("digitalRelease");
        _apps.Movies[0]["inCinemas"] = "2020-02-03T00:00:00Z";
        Assert.Null(Assert.Single(await GetAsync(_anna)).DateOut);

        await AskShowAsync(_ben, 3);
        _apps.AddEpisodes();
        _apps.SetFiles(3, 1, 2);
        AddShowToLibrary((3, 1), (3, 2));
        request = Assert.Single(await GetAsync(_ben));
        Assert.Equal((MediaRequestStep.NotOutYet, 2, 3), (request.Step, request.EpisodesHere, request.EpisodesWanted));
        Assert.True(request.DateOut > DateTime.UtcNow);

        _apps.IsDown = true;
        Assert.Equal((MediaRequestState.OnItsWay, MediaRequestProblem.NotAnswering), (Assert.Single(await GetAsync(_anna)).State, Assert.Single(await GetAsync(_anna)).Problem));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _requests.Dispose();
        }

        base.Dispose(disposing);
    }

    private Task<MediaAskOutcome> ChangeAsync(User user, MediaQuality quality) => _requests.ChangeQualityAsync(user.Id, MediaRequestKind.Movie, Film, quality, CancellationToken.None);

    private string GetProfile()
    {
        var id = _apps.Movies[0]["qualityProfileId"]!.GetValue<int>();
        return _apps.Profiles.Single(i => i["id"]!.GetValue<int>() == id)["name"]!.ToString();
    }

    private void SetFile(int lines)
    {
        _apps.Movies[0]["hasFile"] = true;
        _apps.Movies[0]["movieFile"] = new JsonObject { ["quality"] = FakeApps.Quality(lines) };
    }

    private static string Pick(JsonNode? body, params string[] paths)
        => JsonSerializer.Serialize(paths.Select(path => path.Split('.').Aggregate(body, (node, name) => node?[name])));

    private Movie AddFilmToLibrary()
    {
        var film = new Movie { Id = Guid.NewGuid() };
        film.SetProviderId(MetadataProvider.Tmdb, Film.ToString(CultureInfo.InvariantCulture));
        _library.Add(film);
        return film;
    }

    private Series AddShowToLibrary(params (int Season, int Number)[] episodes)
    {
        var show = _library.OfType<Series>().FirstOrDefault() ?? new Series { Id = Guid.NewGuid() };
        show.SetProviderId(MetadataProvider.Tvdb, Show.ToString(CultureInfo.InvariantCulture));
        _library.Clear();
        _library.Add(show);
        _library.AddRange(episodes.Select(i => new Episode { Id = Guid.NewGuid(), ParentIndexNumber = i.Season, IndexNumber = i.Number }));
        return show;
    }

    private async Task ForgetDownloadsAsync()
    {
        using var context = CreateDbContext();
        context.MediaDownloads.RemoveRange(context.MediaDownloads);
        await context.SaveChangesAsync(CancellationToken.None);
    }

    private void SetSearched(DateTime date)
    {
        using var context = CreateDbContext();
        foreach (var download in context.MediaDownloads)
        {
            download.DateSearched = date;
        }

        context.SaveChanges();
    }

    private Task LookAgainAsync()
    {
        _requests.Forget();
        return _requests.LookAsync(CancellationToken.None);
    }

    private Task<MediaAskOutcome> AskAsync(User user)
        => _requests.AskAsync(user.Id, new MediaAsk(MediaRequestKind.Movie, Film, null, false, false), CancellationToken.None);

    private Task<MediaAskOutcome> AskShowAsync(User user, params int[] seasons)
        => _requests.AskAsync(user.Id, new MediaAsk(MediaRequestKind.Series, Show, seasons, false, false), CancellationToken.None);

    private async Task CancelAsync(User user)
    {
        var request = (await GetAsync(user))[0];
        Assert.Equal(MediaRemoveResult.Removed, await _requests.RemoveAsync(user.Id, request.Id, false, CancellationToken.None));
    }

    private async Task<IReadOnlyList<MediaRequestDto>> GetAsync(User user)
    {
        _requests.Forget();
        return (await _requests.GetAsync(user.Id, CancellationToken.None)).Items;
    }
}
