using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.SyncPlay;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Controller.SyncPlay.PlaybackRequests;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

/// <summary>
/// Addresses from the internet in the queue of a group.
/// </summary>
public sealed class WatchLinkTests : SqliteDbTestFixture
{
    private const string Address = "https://example.com/clip.mp4";

    private static readonly Guid _film = Guid.NewGuid();
    private static readonly long _minute = TimeSpan.FromMinutes(1).Ticks;

    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly User _carl = new("carl", "provider", "provider");
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly Mock<IUserManager> _users = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<IFriends> _friends = new();
    private readonly Mock<ILocalizationManager> _localization = new();
    private readonly List<(string To, PlayQueueUpdate Update)> _queues = [];
    private readonly List<(string To, SendCommand Command)> _commands = [];
    private readonly List<string> _messages = [];

    private SyncPlayManager _live;
    private WatchTogetherManager _manager;

    public WatchLinkTests()
    {
        var everyone = new[] { _anna, _ben, _carl };
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(everyone);
            context.SaveChanges();
        }

        _users.Setup(m => m.GetUsers()).Returns(everyone);
        _users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => everyone.FirstOrDefault(user => user.Id.Equals(id)));
        _friends.Setup(m => m.GetFriendIds(It.IsAny<Guid>())).Returns(everyone.Select(user => user.Id).ToHashSet());
        _localization.Setup(m => m.GetLocalizedString(It.IsAny<string>())).Returns((string key) => key);
        _sessions.Setup(m => m.Sessions).Returns([]);
        _sessions
            .Setup(m => m.SendSyncPlayGroupUpdate(It.IsAny<string>(), It.IsAny<GroupUpdate<PlayQueueUpdate>>(), It.IsAny<CancellationToken>()))
            .Callback((string to, GroupUpdate<PlayQueueUpdate> update, CancellationToken _) => _queues.Add((to, update.Data)))
            .Returns(Task.CompletedTask);
        _sessions
            .Setup(m => m.SendSyncPlayCommand(It.IsAny<string>(), It.IsAny<SendCommand>(), It.IsAny<CancellationToken>()))
            .Callback((string to, SendCommand command, CancellationToken _) => _commands.Add((to, command)))
            .Returns(Task.CompletedTask);
        _sessions
            .Setup(m => m.SendMessageCommand(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MessageCommand>(), It.IsAny<CancellationToken>()))
            .Callback((string _, string to, MessageCommand _, CancellationToken _) => _messages.Add(to))
            .Returns(Task.CompletedTask);
        var item = new Mock<BaseItem> { CallBase = true };
        item.Object.Id = _film;
        item.Object.Name = "Charade";
        item.Object.RunTimeTicks = 120 * _minute;
        item.Setup(i => i.IsVisibleStandalone(It.IsAny<User>())).Returns(true);
        _library.Setup(m => m.GetItemById(_film)).Returns(item.Object);
        (_live, _manager) = Start();
    }

    [Theory]
    [InlineData("https://example.com/a.mp4", true)]
    [InlineData("http://example.com:8080/a%20b.m3u8?token=x&y=1#t=5", true)]
    [InlineData("https://www.youtube.com/watch?v=aqz-KE-bpKQ", true)]
    [InlineData("https://example.com/@somebody/clip", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("example.com/a.mp4", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("ftp://example.com/a.mp4", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:video/mp4;base64,AAAA", false)]
    [InlineData("https://name:secret@example.com/a.mp4", false)]
    [InlineData("https://name@example.com/a.mp4", false)]
    [InlineData("https://@example.com/a.mp4", false)]
    [InlineData("https://example.com\\@other.com/a.mp4", false)]
    [InlineData("https://example.com/a b.mp4", false)]
    [InlineData("https://example.com/a\n.mp4", false)]
    public void Address_HasToBeAPlainWebAddress(string? url, bool isAllowed)
        => Assert.Equal(isAllowed, WatchLinkAddress.IsAllowed(url));

    [Fact]
    public void Address_HasALongestLength()
    {
        const string Start = "https://example.com/";

        Assert.True(WatchLinkAddress.IsAllowed(Start + new string('a', WatchGroupLink.MaxUrlLength - Start.Length)));
        Assert.False(WatchLinkAddress.IsAllowed(Start + new string('a', WatchGroupLink.MaxUrlLength - Start.Length + 1)));
    }

    [Fact]
    public async Task Link_IsOnlyForMembersWhoJoined()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var link = await _manager.AddLinkAsync(_anna.Id, group.Id, Address, WatchLinkKind.File, " Clip ", _minute);

        Assert.Equal("Clip", link!.Title);
        Assert.Equal(_anna.Id, link.AddedBy);
        Assert.Equal([link], await _manager.GetLinksAsync(_anna.Id, group.Id));

        // Ben is only invited, Carl is a stranger
        foreach (var outsider in new[] { _ben, _carl })
        {
            Assert.Null(await _manager.GetLinksAsync(outsider.Id, group.Id));
            Assert.Null(await _manager.AddLinkAsync(outsider.Id, group.Id, Address, WatchLinkKind.File, null, null));
            Assert.False(await _manager.SetLinkRunTimeAsync(outsider.Id, group.Id, link.Id, _minute));
        }
    }

    [Fact]
    public async Task Link_OfAnotherGroup_CannotBePlayed()
    {
        var other = await _manager.CreateGroupAsync(_ben.Id, [_carl.Id]);
        var link = await _manager.AddLinkAsync(_ben.Id, other.Id, Address, WatchLinkKind.File, null, _minute);
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var anna = Session(_anna);
        await _manager.ConnectAsync(anna, group.Id);

        Play(anna, [link!.Id]);

        Assert.Empty(_live.GetWatchGroup(group.Id).Queue);
    }

    [Fact]
    public async Task Queue_MixesFilmsAndLinksAndKnowsWhoAddedThem()
    {
        var (group, anna, ben) = await Together();
        var link = await _manager.AddLinkAsync(_ben.Id, group, Address, WatchLinkKind.File, "Clip", _minute);
        Play(anna, [_film]);
        _live.HandleRequest(ben, new QueueGroupRequest([link!.Id, _film], GroupQueueMode.Queue), CancellationToken.None);

        var queue = _queues[^1].Update.Playlist;
        Assert.Equal([_film, link.Id, _film], queue.Select(item => item.ItemId));
        Assert.Equal([_anna.Id, _ben.Id, _ben.Id], queue.Select(item => item.AddedBy!.Value));

        _live.HandleRequest(anna, new NextItemGroupRequest(queue[0].PlaylistItemId), CancellationToken.None);
        Assert.Equal(1, _live.GetWatchGroup(group).PlayingIndex);
        var card = Assert.Single(await _manager.GetGroupsAsync(_anna.Id));
        Assert.Equal(("Clip", true, _minute), (card.ItemName, card.IsLink, card.RunTimeTicks));

        _live.HandleRequest(anna, new NextItemGroupRequest(queue[1].PlaylistItemId), CancellationToken.None);
        Assert.Equal("Charade", Assert.Single(await _manager.GetGroupsAsync(_anna.Id)).ItemName);
    }

    [Fact]
    public async Task UnknownLength_DoesNotSendAnybodyToTheStart_AndTheFirstReportCounts()
    {
        var (group, anna, _) = await Together();
        var link = await _manager.AddLinkAsync(_anna.Id, group, Address, WatchLinkKind.File, null, null);
        Assert.Equal("example.com", link!.Title);
        Play(anna, [link.Id]);

        _live.HandleRequest(anna, new SeekGroupRequest(5 * _minute), CancellationToken.None);
        Assert.Equal(5 * _minute, _live.GetWatchGroup(group).PositionTicks);

        Assert.True(await _manager.SetLinkRunTimeAsync(_ben.Id, group, link.Id, -1));
        Assert.Null((await _manager.GetLinksAsync(_anna.Id, group))![0].RunTimeTicks);
        Assert.True(await _manager.SetLinkRunTimeAsync(_ben.Id, group, link.Id, 8 * _minute));
        Assert.True(await _manager.SetLinkRunTimeAsync(_anna.Id, group, link.Id, 2 * _minute));
        Assert.Equal(8 * _minute, (await _manager.GetLinksAsync(_anna.Id, group))![0].RunTimeTicks);

        _live.HandleRequest(anna, new SeekGroupRequest(20 * _minute), CancellationToken.None);
        Assert.Equal(8 * _minute, _live.GetWatchGroup(group).PositionTicks);
    }

    [Fact]
    public async Task Link_IsStillThereAfterARestart()
    {
        var (group, anna, ben) = await Together();
        var snapshots = new List<WatchGroupSnapshot>();
        _live.WatchGroupChanged += (_, snapshot) => snapshots.Add(snapshot);
        var link = await _manager.AddLinkAsync(_ben.Id, group, Address, WatchLinkKind.File, "Clip", 10 * _minute);
        Play(anna, [link!.Id, _film], 3 * _minute);
        foreach (var session in new[] { anna, ben })
        {
            _sessions.Raise(m => m.SessionEnded += null, _sessions.Object, new SessionEventArgs { SessionInfo = session });
        }

        foreach (var snapshot in snapshots)
        {
            await _manager.SaveAsync(snapshot);
        }

        _manager.Dispose();
        _live.Dispose();
        (_live, _manager) = Start();

        var card = Assert.Single(await _manager.GetGroupsAsync(_anna.Id));
        Assert.Equal(("Clip", 3 * _minute, false), (card.ItemName, card.PositionTicks, card.IsLive));

        await _manager.ConnectAsync(Session(_anna), group);
        var live = _live.GetWatchGroup(group);
        Assert.Equal([link.Id, _film], live.Queue);
        Assert.Equal([_ben.Id, _anna.Id], live.QueueAddedBy);
        Assert.Equal(3 * _minute, live.PositionTicks);
        Assert.True(live.IsPlaying);
    }

    [Theory]
    [InlineData(WatchGroupBehindMode.PauseEveryone)]
    [InlineData(WatchGroupBehindMode.CatchUp)]
    [InlineData(WatchGroupBehindMode.ShowOnly)]
    public async Task Ad_MakesEverybodyWaitWhateverTheGroupChose_UntilSomebodyGoesOn(WatchGroupBehindMode mode)
    {
        var (group, anna, ben) = await Together();
        await _manager.UpdateGroupAsync(_anna.Id, group, null, mode);
        var link = await _manager.AddLinkAsync(_anna.Id, group, "https://youtu.be/aqz-KE-bpKQ", WatchLinkKind.YouTube, null, 10 * _minute);
        Play(anna, [link!.Id]);
        var item = _queues[^1].Update.Playlist[0].PlaylistItemId;

        // Ben has an advertisement before the video even starts
        _live.HandleRequest(anna, new ReadyGroupRequest(DateTime.UtcNow, 0, false, item), CancellationToken.None);
        Assert.DoesNotContain(_commands, c => c.Command.Command == SendCommandType.Unpause);
        _live.HandleRequest(ben, new BufferGroupRequest(DateTime.UtcNow, 0, false, item) { IsAd = true }, CancellationToken.None);
        _live.HandleRequest(ben, new ReadyGroupRequest(DateTime.UtcNow, 0, false, item), CancellationToken.None);
        Assert.Contains(_commands, c => c.To == anna.Id && c.Command.Command == SendCommandType.Unpause);

        // And one in the middle
        _commands.Clear();
        _live.HandleRequest(ben, new BufferGroupRequest(DateTime.UtcNow, 0, true, item) { IsAd = true }, CancellationToken.None);
        Assert.Contains(_commands, c => c.To == anna.Id && c.Command.Command == SendCommandType.Pause);

        // Anna does not want to wait, and Ben's advertisement does not stop her a second time
        _commands.Clear();
        _live.HandleRequest(anna, new UnpauseGroupRequest(), CancellationToken.None);
        Assert.Contains(_commands, c => c.To == anna.Id && c.Command.Command == SendCommandType.Unpause);
        _commands.Clear();
        _live.HandleRequest(ben, new BufferGroupRequest(DateTime.UtcNow, 0, true, item) { IsAd = true }, CancellationToken.None);
        Assert.DoesNotContain(_commands, c => c.Command.Command == SendCommandType.Pause);
    }

    [Fact]
    public async Task SlowConnection_OnlyStopsTheOthersWhenTheGroupWantsThat()
    {
        var (group, anna, ben) = await Together();
        await _manager.UpdateGroupAsync(_anna.Id, group, null, WatchGroupBehindMode.CatchUp);
        var link = await _manager.AddLinkAsync(_anna.Id, group, Address, WatchLinkKind.File, null, 10 * _minute);
        Play(anna, [link!.Id]);
        var item = _queues[^1].Update.Playlist[0].PlaylistItemId;
        _live.HandleRequest(anna, new ReadyGroupRequest(DateTime.UtcNow, 0, false, item), CancellationToken.None);
        Assert.Contains(_commands, c => c.Command.Command == SendCommandType.Unpause);
        _commands.Clear();

        _live.HandleRequest(ben, new BufferGroupRequest(DateTime.UtcNow, 0, true, item), CancellationToken.None);

        Assert.DoesNotContain(_commands, c => c.Command.Command == SendCommandType.Pause);
    }

    [Fact]
    public async Task AnotherApp_IsToldAndLeftOutUntilTheNextFilm()
    {
        var (group, anna, ben) = await Together();
        var tv = Session(_carl);
        await _manager.InviteAsync(_anna.Id, group, [_carl.Id]);
        await _manager.ConnectAsync(tv, group);
        _live.LeaveGroup(tv, new LeaveGroupRequest(), CancellationToken.None);
        // The app of another maker knows nothing but the plain request
        _live.JoinGroup(tv, new JoinGroupRequest(group), CancellationToken.None);
        var link = await _manager.AddLinkAsync(_anna.Id, group, Address, WatchLinkKind.File, "Clip", 10 * _minute);
        var snapshots = new List<WatchGroupSnapshot>();
        _live.WatchGroupChanged += (_, snapshot) => snapshots.Add(snapshot);

        Play(anna, [_film, link!.Id]);
        var film = _queues.Last(q => q.To == tv.Id).Update;
        Assert.Equal([_film], film.Playlist.Select(i => i.ItemId));
        Assert.Equal(0, film.PlayingItemIndex);

        _commands.Clear();
        _live.HandleRequest(anna, new NextItemGroupRequest(film.Playlist[0].PlaylistItemId), CancellationToken.None);
        var nothing = _queues.Last(q => q.To == tv.Id).Update;
        Assert.Empty(nothing.Playlist);
        Assert.Equal(-1, nothing.PlayingItemIndex);
        Assert.Equal(SendCommandType.Stop, Assert.Single(_commands, c => c.To == tv.Id).Command.Command);

        // Nobody waits for it, and it hears nothing about the video
        var item = _queues.Last(q => q.To == anna.Id).Update.Playlist[1].PlaylistItemId;
        _live.HandleRequest(anna, new ReadyGroupRequest(DateTime.UtcNow, 0, false, item), CancellationToken.None);
        _live.HandleRequest(ben, new ReadyGroupRequest(DateTime.UtcNow, 0, false, item), CancellationToken.None);
        Assert.Contains(_commands, c => c.To == anna.Id && c.Command.Command == SendCommandType.Unpause);
        Assert.Single(_commands, c => c.To == tv.Id);

        // Coming in the middle of the video does not stop it for the others either
        _live.LeaveGroup(tv, new LeaveGroupRequest(), CancellationToken.None);
        _commands.Clear();
        _live.JoinGroup(tv, new JoinGroupRequest(group), CancellationToken.None);
        Assert.DoesNotContain(_commands, c => c.Command.Command == SendCommandType.Pause);
        Assert.Empty(_queues.Last(q => q.To == tv.Id).Update.Playlist);

        foreach (var snapshot in snapshots)
        {
            await _manager.TellLeftOutAsync(snapshot);
        }

        Assert.Equal([tv.Id], _messages);

        _live.HandleRequest(anna, new PreviousItemGroupRequest(item), CancellationToken.None);
        var again = _queues.Last(q => q.To == tv.Id).Update;
        Assert.Equal((PlayQueueUpdateReason.NewPlaylist, 0), (again.Reason, again.PlayingItemIndex));
        Assert.Equal([_film], again.Playlist.Select(i => i.ItemId));
    }

    [Fact]
    public async Task Links_GoWithTheGroup()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        await _manager.AddLinkAsync(_anna.Id, group.Id, Address, WatchLinkKind.File, null, null);

        await _manager.LeaveAsync(_anna.Id, group.Id);

        using var context = CreateDbContext();
        Assert.Empty(context.WatchGroupLinks);
    }

    protected override void Dispose(bool disposing)
    {
        _manager.Dispose();
        _live.Dispose();
        base.Dispose(disposing);
    }

    private async Task<(Guid Group, SessionInfo Anna, SessionInfo Ben)> Together()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var anna = Session(_anna);
        var ben = Session(_ben);
        await _manager.ConnectAsync(anna, group.Id);
        await _manager.ConnectAsync(ben, group.Id);
        return (group.Id, anna, ben);
    }

    private void Play(SessionInfo session, IReadOnlyList<Guid> queue, long position = 0)
        => _live.HandleRequest(session, new PlayGroupRequest(queue, 0, position), CancellationToken.None);

    private (SyncPlayManager Live, WatchTogetherManager Manager) Start()
    {
        var live = new SyncPlayManager(NullLoggerFactory.Instance, _users.Object, _sessions.Object, _library.Object);
        var manager = new WatchTogetherManager(CreateDbContextFactory(), live, _sessions.Object, _users.Object, _library.Object, _friends.Object, Mock.Of<INotifications>(), _localization.Object, NullLogger<WatchTogetherManager>.Instance);
        return (live, manager);
    }

    private SessionInfo Session(User user)
        => new(_sessions.Object, NullLogger.Instance) { Id = user.Username, UserId = user.Id, UserName = user.Username };
}
