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
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

public sealed class WatchTogetherManagerTests : SqliteDbTestFixture
{
    private static readonly Guid _film = Guid.NewGuid();
    private static readonly long _hour = TimeSpan.FromHours(1).Ticks;

    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly User _carl = new("carl", "provider", "provider");
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly Mock<IUserManager> _users = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<IFriends> _friends = new();
    private readonly Mock<INotifications> _notifications = new();
    private readonly Mock<ILocalizationManager> _localization = new();

    private SyncPlayManager _live;
    private WatchTogetherManager _manager;
    private Guid _playlistItemId;

    public WatchTogetherManagerTests()
    {
        var everyone = new[] { _anna, _ben, _carl };
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(everyone);
            context.SaveChanges();
        }

        _users.Setup(m => m.GetUsers()).Returns(everyone);
        _users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => everyone.FirstOrDefault(user => user.Id.Equals(id)));
        _sessions.Setup(m => m.Sessions).Returns([]);
        _friends.Setup(m => m.GetFriendIds(It.IsAny<Guid>())).Returns(everyone.Select(user => user.Id).ToHashSet());

        var item = new Mock<BaseItem> { CallBase = true };
        item.Object.Id = _film;
        item.Object.Name = "Charade";
        item.Object.RunTimeTicks = 2 * _hour;
        item.Setup(i => i.IsVisibleStandalone(It.IsAny<User>())).Returns(true);
        _library.Setup(m => m.GetItemById(_film)).Returns(item.Object);

        (_live, _manager) = Start();
    }

    private async Task<Guid[]> GetWaitedForAsync(Guid groupId)
        => (await _manager.GetGroupsAsync(_anna.Id))
            .Single(group => group.Id.Equals(groupId))
            .Members
            .Where(member => member.IsWaitedFor)
            .Select(member => member.UserId)
            .ToArray();

    [Fact]
    public async Task CreateGroup_WithTheSamePeopleAgain_FindsTheirGroup()
    {
        var first = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var second = await _manager.CreateGroupAsync(_ben.Id, [_anna.Id]);
        var other = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id, _carl.Id]);

        Assert.Equal(first.Id, second.Id);
        Assert.NotEqual(first.Id, other.Id);
        Assert.Equal([0, 1, 2], other.Members.Select(member => member.Color));
    }

    [Fact]
    public async Task CreateGroup_WithSomebodyWhoIsNotAFriend_LeavesThemOut()
    {
        _friends.Setup(m => m.GetFriendIds(_anna.Id)).Returns(new HashSet<Guid> { _ben.Id });

        Assert.Equal(["ben"], _manager.GetPeople(_anna.Id).Select(person => person.Name));
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id, _carl.Id]);
        Assert.Equal(2, group.Members.Count);
    }

    [Fact]
    public async Task Connect_ByAnInvitedPerson_AcceptsTheInvitation()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var invitation = Assert.Single(await _manager.GetGroupsAsync(_ben.Id));
        Assert.False(invitation.IsJoined);
        Assert.Equal("anna", invitation.InvitedBy);

        Assert.True(await _manager.ConnectAsync(Session(_ben), group.Id));

        var joined = Assert.Single(await _manager.GetGroupsAsync(_ben.Id));
        Assert.True(joined.IsJoined);
        Assert.True(joined.Members.Single(member => member.UserId.Equals(_ben.Id)).IsConnected);
    }

    [Fact]
    public async Task Group_IsInvisibleToOthers()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        await _manager.ConnectAsync(Session(_anna), group.Id);

        var stranger = Session(_carl);
        Assert.False(await _manager.ConnectAsync(stranger, group.Id));
        Assert.False(await _manager.LeaveAsync(_carl.Id, group.Id));
        Assert.False(await _manager.InviteAsync(_carl.Id, group.Id, [_carl.Id]));
        Assert.Empty(_live.ListGroups(stranger, new ListGroupsRequest()));
        Assert.Null(_live.GetGroup(stranger, group.Id));

        _live.JoinGroup(stranger, new JoinGroupRequest(group.Id), CancellationToken.None);
        Assert.False(_live.IsUserActive(_carl.Id));
    }

    [Fact]
    public async Task Invited_CannotInviteOrChangeSettingsBeforeJoining()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);

        Assert.False(await _manager.InviteAsync(_ben.Id, group.Id, [_carl.Id]));
        Assert.False(await _manager.UpdateGroupAsync(_ben.Id, group.Id, "Mine", WatchGroupBehindMode.ShowOnly));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Connect_AfterEveryoneWasGone_ContinuesWhereItWas(bool serverRestarted)
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var snapshots = new List<WatchGroupSnapshot>();
        _live.WatchGroupChanged += (_, snapshot) => snapshots.Add(snapshot);

        var session = Session(_anna);
        await _manager.ConnectAsync(session, group.Id);
        _live.HandleRequest(session, new PlayGroupRequest([_film], 0, _hour), CancellationToken.None);
        _sessions.Raise(m => m.SessionEnded += null, _sessions.Object, new SessionEventArgs { SessionInfo = session });
        foreach (var snapshot in snapshots.ToList())
        {
            await _manager.SaveAsync(snapshot);
        }

        Assert.Null(_live.GetWatchGroup(group.Id));
        if (serverRestarted)
        {
            _manager.Dispose();
            _live.Dispose();
            (_live, _manager) = Start();
        }

        var remembered = Assert.Single(await _manager.GetGroupsAsync(_anna.Id));
        Assert.Equal("Charade", remembered.ItemName);
        Assert.Equal(_hour, remembered.PositionTicks);
        Assert.False(remembered.IsLive);

        await _manager.ConnectAsync(Session(_anna), group.Id);

        var live = _live.GetWatchGroup(group.Id);
        Assert.NotNull(live);
        Assert.Equal([_film], live.Queue);
        Assert.Equal(_hour, live.PositionTicks);
        Assert.True(live.IsPlaying);
    }

    [Fact]
    public async Task Leave_DisconnectsAndTheLastOneRemovesTheGroup()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        await _manager.ConnectAsync(Session(_anna), group.Id);
        await _manager.ConnectAsync(Session(_ben), group.Id);

        Assert.True(await _manager.LeaveAsync(_anna.Id, group.Id));
        Assert.False(_live.IsUserActive(_anna.Id));
        Assert.True(_live.IsUserActive(_ben.Id));
        Assert.Empty(await _manager.GetGroupsAsync(_anna.Id));

        Assert.True(await _manager.LeaveAsync(_ben.Id, group.Id));
        using var context = CreateDbContext();
        Assert.Empty(context.WatchGroups);
    }

    [Theory]
    [InlineData(WatchGroupBehindMode.PauseEveryone, false)]
    [InlineData(WatchGroupBehindMode.CatchUp, true)]
    [InlineData(WatchGroupBehindMode.ShowOnly, true)]
    public async Task SomebodyBuffers_OnlyPausesTheOthersWhenTheGroupWantsThat(WatchGroupBehindMode mode, bool keepsPlaying)
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        await _manager.UpdateGroupAsync(_anna.Id, group.Id, null, mode);
        var anna = Session(_anna);
        var ben = Session(_ben);
        await _manager.ConnectAsync(anna, group.Id);
        await _manager.ConnectAsync(ben, group.Id);
        _live.HandleRequest(anna, new PlayGroupRequest([_film], 0, 0), CancellationToken.None);

        var commands = new List<SendCommandType>();
        _sessions
            .Setup(m => m.SendSyncPlayCommand(anna.Id, It.IsAny<SendCommand>(), It.IsAny<CancellationToken>()))
            .Callback((string _, SendCommand command, CancellationToken _) => commands.Add(command.Command))
            .Returns(Task.CompletedTask);

        var playlistItem = _playlistItemId;
        foreach (var session in new[] { anna, ben })
        {
            _live.HandleRequest(session, new ReadyGroupRequest(DateTime.UtcNow, 0, false, playlistItem), CancellationToken.None);
        }

        Assert.Contains(SendCommandType.Unpause, commands);
        commands.Clear();

        _live.HandleRequest(ben, new BufferGroupRequest(DateTime.UtcNow, 0, false, playlistItem), CancellationToken.None);

        Assert.Equal(!keepsPlaying, commands.Contains(SendCommandType.Pause));
        Assert.Equal(keepsPlaying ? [] : [_ben.Id], await GetWaitedForAsync(group.Id));

        // The connection of ben comes back, and the film goes on
        _live.HandleRequest(ben, new ReadyGroupRequest(DateTime.UtcNow, 0, false, playlistItem), CancellationToken.None);
        Assert.Empty(await GetWaitedForAsync(group.Id));
    }

    [Fact]
    public async Task Chat_IsForMembersAndGoesWithTheGroup()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var told = new List<(List<Guid> Users, WatchTogetherUpdate Update)>();
        _sessions
            .Setup(m => m.SendMessageToUserSessions(It.IsAny<List<Guid>>(), SessionMessageType.WatchTogether, It.IsAny<WatchTogetherUpdate>(), It.IsAny<CancellationToken>()))
            .Callback((List<Guid> users, SessionMessageType _, WatchTogetherUpdate update, CancellationToken _) => told.Add((users, update)))
            .Returns(Task.CompletedTask);

        // An invitation is not enough to read along
        Assert.Null(await _manager.GetMessagesAsync(_ben.Id, group.Id, null, 50));
        Assert.Null(await _manager.SendMessageAsync(_ben.Id, group.Id, "hello"));

        await _manager.ConnectAsync(Session(_ben), group.Id);
        told.Clear();
        var first = await _manager.SendMessageAsync(_anna.Id, group.Id, " <b>first</b> ");
        await _manager.SendMessageAsync(_ben.Id, group.Id, "second");
        await _manager.SendMessageAsync(_anna.Id, group.Id, "third");

        Assert.Equal("<b>first</b>", first!.Text);
        Assert.Equal("anna", first.Name);
        var (receivers, update) = told[0];
        Assert.Equal(new[] { _anna.Id, _ben.Id }.Order(), receivers.Order());
        Assert.Equal(first, update.Message);

        var latest = await _manager.GetMessagesAsync(_ben.Id, group.Id, null, 2);
        Assert.Equal(["second", "third"], latest!.Select(message => message.Text));
        var older = await _manager.GetMessagesAsync(_ben.Id, group.Id, latest![0].Id, 50);
        Assert.Equal(["<b>first</b>"], older!.Select(message => message.Text));

        await _manager.LeaveAsync(_anna.Id, group.Id);
        Assert.Null(await _manager.GetMessagesAsync(_anna.Id, group.Id, null, 50));
        await _manager.LeaveAsync(_ben.Id, group.Id);
        using var context = CreateDbContext();
        Assert.Empty(context.WatchGroupMessages);
    }

    [Fact]
    public async Task Status_ReachesOnlyThoseWhoAreWatching()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id, _carl.Id]);
        var anna = Session(_anna);
        Assert.False(await _manager.ReportStatusAsync(anna, new WatchStatusDto(), false, 0));

        await _manager.ConnectAsync(anna, group.Id);
        await _manager.ConnectAsync(Session(_ben), group.Id);
        var told = new List<(List<Guid> Users, WatchTogetherUpdate Update)>();
        _sessions
            .Setup(m => m.SendMessageToUserSessions(It.IsAny<List<Guid>>(), SessionMessageType.WatchTogether, It.IsAny<WatchTogetherUpdate>(), It.IsAny<CancellationToken>()))
            .Callback((List<Guid> users, SessionMessageType _, WatchTogetherUpdate update, CancellationToken _) => told.Add((users, update)))
            .Returns(Task.CompletedTask);

        Assert.True(await _manager.ReportStatusAsync(anna, new WatchStatusDto { PositionTicks = _hour }, false, 20));

        var (receivers, message) = Assert.Single(told);
        Assert.Equal(new[] { _anna.Id, _ben.Id }.Order(), receivers.Order());
        Assert.Equal(group.Id, message.GroupId);
        Assert.Equal(_anna.Id, message.Status!.UserId);
        Assert.Equal(_hour, message.Status.PositionTicks);
    }

    [Theory]
    [InlineData(false, false, 0, null, WatchDelayReason.None)]
    [InlineData(true, true, 0.5, null, WatchDelayReason.Connection)]
    [InlineData(false, true, 1, null, WatchDelayReason.Connection)]
    [InlineData(false, true, 30, null, WatchDelayReason.None)]
    [InlineData(true, true, 30, null, WatchDelayReason.Device)]
    [InlineData(true, true, 0, 0.0, WatchDelayReason.Server)]
    [InlineData(true, true, 0, 50.05, WatchDelayReason.Server)]
    [InlineData(true, true, 0, 60.0, WatchDelayReason.Connection)]
    [InlineData(true, true, 0, 100.0, WatchDelayReason.Connection)]
    public void DelayReason_TellsTheConnectionFromTheServer(bool isStalled, bool isBehind, double bufferedSeconds, double? converted, WatchDelayReason expected)
    {
        var conversion = converted is null or 0 ? null : new TranscodingInfo { CompletionPercentage = converted };

        Assert.Equal(expected, WatchTogetherManager.GetDelayReason(isStalled, isBehind, bufferedSeconds, converted is not null, conversion, _hour, 2 * _hour));
    }

    [Theory]
    [InlineData(null, WatchDelayReason.Connection)]
    [InlineData(3L, WatchDelayReason.Server)]
    public async Task Status_AfterAJump_LooksAtThePartThatIsNeeded(long? waitsForHours, WatchDelayReason expected)
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var anna = Session(_anna);
        await _manager.ConnectAsync(anna, group.Id);
        anna.PlayState = new PlayerStateInfo { PlayMethod = PlayMethod.Transcode };
        anna.NowPlayingItem = new BaseItemDto { RunTimeTicks = 4 * _hour };
        anna.TranscodingInfo = new TranscodingInfo { CompletionPercentage = 50 };
        var status = new WatchStatusDto { PositionTicks = _hour, IsStalled = true };

        Assert.True(await _manager.ReportStatusAsync(anna, status, true, 0, waitsForHours * _hour));

        Assert.Equal(expected, status.Reason);
    }

    [Fact]
    public async Task Status_OfSomebodyWhoIsStillWriting_SaysSo()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var anna = Session(_anna);
        await _manager.ConnectAsync(anna, group.Id);
        var status = new WatchStatusDto { PositionTicks = _hour, IsPlaying = true };

        Assert.True(await _manager.ReportStatusAsync(anna, status, false, 0, null, WatchDelayReason.Writing));

        Assert.Equal(WatchDelayReason.Writing, status.Reason);
    }

    protected override void Dispose(bool disposing)
    {
        _manager.Dispose();
        _live.Dispose();
        base.Dispose(disposing);
    }

    private (SyncPlayManager Live, WatchTogetherManager Manager) Start()
    {
        _sessions
            .Setup(m => m.SendSyncPlayGroupUpdate(It.IsAny<string>(), It.IsAny<GroupUpdate<PlayQueueUpdate>>(), It.IsAny<CancellationToken>()))
            .Callback((string _, GroupUpdate<PlayQueueUpdate> update, CancellationToken _) => _playlistItemId = update.Data.Playlist.Count > 0 ? update.Data.Playlist[0].PlaylistItemId : Guid.Empty)
            .Returns(Task.CompletedTask);
        var live = new SyncPlayManager(NullLoggerFactory.Instance, _users.Object, _sessions.Object, _library.Object);
        var manager = new WatchTogetherManager(CreateDbContextFactory(), live, _sessions.Object, _users.Object, _library.Object, _friends.Object, _notifications.Object, _localization.Object, NullLogger<WatchTogetherManager>.Instance);
        return (live, manager);
    }

    private SessionInfo Session(User user)
        => new(_sessions.Object, NullLogger.Instance) { Id = user.Username, UserId = user.Id, UserName = user.Username };
}
