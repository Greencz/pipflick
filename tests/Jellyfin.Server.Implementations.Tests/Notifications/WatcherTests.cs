using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Emby.Server.Implementations.Notifications;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Events.Consumers.Library;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.Requests;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

/// <summary>
/// Who hears about groups, new episodes and requests.
/// </summary>
public sealed class WatcherTests : PushTestBase
{
    private readonly List<NotificationDraft> _added = [];
    private readonly List<string> _withdrawn = [];
    private readonly Mock<INotifications> _notifications = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<ISyncPlayManager> _live = new();
    private readonly Guid _film = Guid.NewGuid();
    private readonly Guid _group = Guid.NewGuid();

    public WatcherTests()
    {
        _notifications.Setup(m => m.Add(It.IsAny<NotificationDraft>())).Callback(_added.Add);
        _notifications.Setup(m => m.Withdraw(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<bool>())).Callback((string topic, IReadOnlyCollection<Guid>? _, bool _) => _withdrawn.Add(topic));
        _notifications.Setup(m => m.WithdrawFromDevices(It.IsAny<string>())).Callback(_withdrawn.Add);
        _library.Setup(m => m.GetItemById(_film)).Returns(Visible(_film, "Charade", _ => true));
    }

    [Fact]
    public async Task Group_TellsThoseWhoAreNotThere_Once()
    {
        using var watcher = await Group(true, false);
        await watcher.LookAsync(Snapshot(isPlaying: false));
        Assert.Empty(_added);

        await watcher.LookAsync(Snapshot());
        await watcher.LookAsync(Snapshot());
        Assert.Equal(2, _added.Count);
        var joined = _added.Single(i => i.Event == NotificationEvent.GroupStarted);
        Assert.Equal([Ben.Id], joined.UserIds);
        Assert.Equal((Anna.Id, "Charade", _group), (joined.ActorId, joined.Details.Title, joined.Details.TargetId));
        Assert.Equal([Carl.Id], _added.Single(i => i.Event == NotificationEvent.GroupInvited).UserIds);
    }

    [Fact]
    public async Task Group_AfterARefresh_IsNoNewStart_ButAfterTheEndItIs()
    {
        using var watcher = await Group(true, true);
        await watcher.LookAsync(Snapshot());
        await watcher.LookAsync(Snapshot(isIdle: true));
        Clock.Advance(TimeSpan.FromSeconds(20));
        watcher.Sweep();
        await watcher.LookAsync(Snapshot());
        Clock.Advance(TimeSpan.FromMinutes(5));
        watcher.Sweep();
        Assert.Single(_added);
        Assert.Empty(_withdrawn);

        await watcher.LookAsync(Snapshot(isIdle: true));
        Clock.Advance(GroupStartWatcher.EndsAfter);
        watcher.Sweep();
        Assert.Equal([NotificationTopics.Group(_group)], _withdrawn);
        await watcher.LookAsync(Snapshot());
        Assert.Equal(2, _added.Count);
    }

    [Fact]
    public async Task Group_AfterARestartOfTheServer_IsNoNewStart()
    {
        using var watcher = await Group(true, true, isPlaying: true);
        await watcher.RememberAsync();
        await watcher.LookAsync(Snapshot());
        Assert.Empty(_added);
    }

    [Fact]
    public async Task Group_WatchingWhatSomebodyMayNotSee_LeavesThemOut()
    {
        _library.Setup(m => m.GetItemById(_film)).Returns(Visible(_film, "Charade", user => user.Id.Equals(Carl.Id)));
        using var watcher = await Group(true, true);
        await watcher.LookAsync(Snapshot());
        Assert.Equal([Carl.Id], Assert.Single(_added).UserIds);
    }

    [Fact]
    public async Task Group_WithALink_SaysItsName_AndNeverItsAddress()
    {
        using var watcher = await Group(true, false);
        var link = Guid.NewGuid();
        var context = CreateDbContext();
        await using (context)
        {
            context.WatchGroupLinks.Add(new WatchGroupLink { Id = link, GroupId = _group, Url = "https://example.org/holiday.mp4?key=secret", Title = "Holiday 2026", AddedBy = Anna.Id, DateAdded = Clock.GetUtcNow().UtcDateTime });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await watcher.LookAsync(new WatchGroupSnapshot(_group, new HashSet<Guid> { Anna.Id }, [link], 0, 0, true, false, false));
        Assert.Equal(["Holiday 2026", "Holiday 2026"], _added.Select(i => i.Details.Title));
        Assert.Equal(new HashSet<Guid> { Ben.Id, Carl.Id }, _added.SelectMany(i => i.UserIds).ToHashSet());
        Assert.DoesNotContain("example.org", System.Text.Json.JsonSerializer.Serialize(_added), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Episodes_ReachThoseWhoWatchTheSeries()
    {
        var (series, episodes, userData) = Series(3);
        // Ben watched some of it, Carl follows it, Anna neither
        _library.Setup(m => m.GetItemList(It.Is<InternalItemsQuery>(i => i.User != null && i.User.Id.Equals(Ben.Id) && i.IsPlayed == true))).Returns([episodes[0]]);
        userData.Setup(m => m.GetUserData(Carl, series)).Returns(new UserItemData { Key = "x", IsFavorite = true });
        // and Carl saw the first one elsewhere
        userData.Setup(m => m.GetUserData(Carl, episodes[0])).Returns(new UserItemData { Key = "x", Played = true });
        using var watcher = Episodes(userData);

        foreach (var episode in episodes)
        {
            _library.Raise(m => m.ItemAdded += null, _library.Object, new ItemChangeEventArgs { Item = episode });
            Clock.Advance(TimeSpan.FromSeconds(30));
            await watcher.TellDueAsync();
        }

        Assert.Empty(_added);
        Clock.Advance(NewEpisodeWatcher.CollectFor);
        await watcher.TellDueAsync();
        Assert.Equal(2, _added.Count);
        var bens = _added.Single(i => i.UserIds.Contains(Ben.Id));
        Assert.Equal((3, 1, "North Station", series.Id), (bens.Details.Count, bens.Details.Episode, bens.Details.Title, bens.Details.ParentId));
        Assert.Equal((2, 2), (_added.Single(i => i.UserIds.Contains(Carl.Id)).Details.Count, _added.Single(i => i.UserIds.Contains(Carl.Id)).Details.Episode));

        await watcher.TellDueAsync();
        Assert.Equal(2, _added.Count);
    }

    [Fact]
    public async Task Episodes_ThatOnlyGotABetterFile_AreNoNews()
    {
        var (_, episodes, userData) = Series(1);
        _library.Setup(m => m.GetItemList(It.IsAny<InternalItemsQuery>())).Returns([episodes[0]]);
        using var watcher = Episodes(userData);
        _library.Raise(m => m.ItemRemoved += null, _library.Object, new ItemChangeEventArgs { Item = episodes[0] });
        _library.Raise(m => m.ItemAdded += null, _library.Object, new ItemChangeEventArgs { Item = episodes[0] });
        Clock.Advance(NewEpisodeWatcher.CollectFor);
        await watcher.TellDueAsync();
        Assert.Empty(_added);
    }

    [Fact]
    public async Task Episodes_SomebodyStillWaitsFor_AreToldAsTheirRequest()
    {
        var (series, episodes, userData) = Series(1);
        using (var context = CreateDbContext())
        {
            context.MediaRequests.Add(new MediaRequest { Id = Guid.NewGuid(), UserId = Ben.Id, Kind = MediaRequestKind.Series, ExternalId = 1, Title = "x", ItemId = series.Id, DateAsked = DateTime.UtcNow });
            context.MediaRequests.Add(new MediaRequest { Id = Guid.NewGuid(), UserId = Carl.Id, Kind = MediaRequestKind.Series, ExternalId = 1, Title = "x", ItemId = series.Id, DateAsked = DateTime.UtcNow, DateArrived = DateTime.UtcNow, WantsNewEpisodes = true });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        _library.Setup(m => m.GetItemList(It.Is<InternalItemsQuery>(i => i.User != null && i.User.Id.Equals(Ben.Id)))).Returns([episodes[0]]);
        using var watcher = Episodes(userData);
        _library.Raise(m => m.ItemAdded += null, _library.Object, new ItemChangeEventArgs { Item = episodes[0] });
        Clock.Advance(NewEpisodeWatcher.CollectFor);
        await watcher.TellDueAsync();
        Assert.Equal([Carl.Id], Assert.Single(_added).UserIds);
    }

    [Theory]
    [InlineData(MediaRequestNews.Asked, "ben", NotificationKind.AdminRequest, NotificationEvent.RequestAsked, "asked:Movie:19")]
    [InlineData(MediaRequestNews.Started, "ben", NotificationKind.AdminRequest, NotificationEvent.RequestStarted, "asked:Movie:19")]
    [InlineData(MediaRequestNews.DiskFull, "ben", NotificationKind.AdminDisk, NotificationEvent.DiskFull, "disk:Movie")]
    [InlineData(MediaRequestNews.Stuck, "ben", NotificationKind.AdminRequest, NotificationEvent.RequestStuck, "asked:Movie:19")]
    [InlineData(MediaRequestNews.Stuck, null, NotificationKind.Request, NotificationEvent.RequestStuck, "request:Movie:19")]
    [InlineData(MediaRequestNews.Declined, null, NotificationKind.Request, NotificationEvent.RequestDeclined, "request:Movie:19")]
    [InlineData(MediaRequestNews.QualityChanged, "ben", NotificationKind.Request, NotificationEvent.RequestQualityChanged, "request:Movie:19")]
    [InlineData(MediaRequestNews.QualityChanged, null, NotificationKind.Request, NotificationEvent.RequestQualityChanged, "request:Movie:19")]
    [InlineData(MediaRequestNews.PartlyHere, null, NotificationKind.Request, NotificationEvent.RequestPartlyHere, "partly:Movie:19")]
    [InlineData(MediaRequestNews.Here, null, NotificationKind.Request, NotificationEvent.RequestHere, "request:Movie:19")]
    public async Task Requests_GoWhereTheyBelong(MediaRequestNews news, string? askedBy, NotificationKind kind, NotificationEvent what, string topic)
    {
        await new MediaRequestNewsRecorder(_notifications.Object).OnEvent(News(news, askedBy));
        var draft = Assert.Single(_added);
        Assert.Equal((kind, what, topic, askedBy), (draft.Kind, draft.Event, draft.Topic, draft.Details.AskedBy));
        Assert.Equal(
            news switch
            {
                MediaRequestNews.Here => ["asked:Movie:19", "partly:Movie:19"],
                MediaRequestNews.Declined => ["asked:Movie:19"],
                _ => []
            },
            _withdrawn);
    }

    [Fact]
    public async Task RequestThatWasTakenBack_IsNothingToAnswerAnyMore()
    {
        await new MediaRequestNewsRecorder(_notifications.Object).OnEvent(News(MediaRequestNews.Cancelled, null));
        Assert.Empty(_added);
        Assert.Equal(["asked:Movie:19"], _withdrawn);
    }

    private static BaseItem Visible(Guid id, string name, Func<User, bool> isVisible)
    {
        var item = new Mock<BaseItem> { CallBase = true };
        item.Object.Id = id;
        item.Object.Name = name;
        item.Setup(i => i.IsVisibleStandalone(It.IsAny<User>())).Returns(isVisible);
        return item.Object;
    }

    private MediaRequestNewsEventArgs News(MediaRequestNews news, string? askedBy)
        => new() { News = news, UserIds = [Anna.Id], Kind = MediaRequestKind.Movie, ExternalId = 19, Title = "Metropolis", AskedBy = askedBy };

    private WatchGroupSnapshot Snapshot(bool isPlaying = true, bool isIdle = false)
        => new(_group, isIdle ? new HashSet<Guid>() : new HashSet<Guid> { Anna.Id }, [_film], 0, 0, isPlaying && !isIdle, isIdle, false);

    private async Task<GroupStartWatcher> Group(bool benJoined, bool carlJoined, bool isPlaying = false)
    {
        var now = Clock.GetUtcNow().UtcDateTime;
        var context = CreateDbContext();
        await using (context)
        {
            var group = new WatchGroup { Id = _group, Queue = [_film], DateCreated = now, DateLastActivity = now, IsPlaying = isPlaying };
            group.Members.Add(new WatchGroupMember { GroupId = _group, UserId = Anna.Id, IsJoined = true });
            group.Members.Add(new WatchGroupMember { GroupId = _group, UserId = Ben.Id, IsJoined = benJoined });
            group.Members.Add(new WatchGroupMember { GroupId = _group, UserId = Carl.Id, IsJoined = carlJoined });
            context.WatchGroups.Add(group);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        return new GroupStartWatcher(_live.Object, _notifications.Object, CreateDbContextFactory(), _library.Object, Users.Object, Clock, NullLogger<GroupStartWatcher>.Instance);
    }

    private NewEpisodeWatcher Episodes(Mock<IUserDataManager> userData)
        => new(_library.Object, Users.Object, userData.Object, _notifications.Object, CreateDbContextFactory(), Clock, NullLogger<NewEpisodeWatcher>.Instance);

    private (Series Series, List<Episode> Episodes, Mock<IUserDataManager> UserData) Series(int count)
    {
        var series = new Mock<Series> { CallBase = true };
        series.Object.Id = Guid.NewGuid();
        series.Object.Name = "North Station";
        series.Setup(m => m.IsVisible(It.IsAny<User>(), It.IsAny<bool>())).Returns(true);
        _library.Setup(m => m.GetItemById(series.Object.Id)).Returns(series.Object);
        _library.Setup(m => m.GetItemList(It.IsAny<InternalItemsQuery>())).Returns([]);
        var episodes = Enumerable.Range(1, count).Select(number =>
        {
            var episode = new Mock<Episode> { CallBase = true };
            episode.Object.Id = Guid.NewGuid();
            episode.Object.SeriesId = series.Object.Id;
            episode.Object.ParentIndexNumber = 2;
            episode.Object.IndexNumber = number;
            episode.Setup(m => m.IsVisible(It.IsAny<User>(), It.IsAny<bool>())).Returns(true);
            _library.Setup(m => m.GetItemById(episode.Object.Id)).Returns(episode.Object);
            return episode.Object;
        }).ToList();
        return (series.Object, episodes, new Mock<IUserDataManager>());
    }
}
