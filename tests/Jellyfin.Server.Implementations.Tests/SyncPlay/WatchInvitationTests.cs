using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.SyncPlay;
using Jellyfin.Data;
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
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

public sealed class WatchInvitationTests : SqliteDbTestFixture
{
    private static readonly Guid _film = Guid.NewGuid();

    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly User _carl = new("carl", "provider", "provider");
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly Mock<IUserManager> _users = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<IFriends> _friends = new();
    private readonly Mock<INotifications> _notifications = new();
    private readonly List<NotificationDraft> _told = [];
    private readonly HashSet<Guid> _mayNotSee = [];
    private readonly StoppedClock _clock = new();
    private readonly SyncPlayManager _live;
    private readonly WatchTogetherManager _manager;

    public WatchInvitationTests()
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
        // Only these two know each other
        _friends.Setup(m => m.GetFriendIds(_anna.Id)).Returns(new HashSet<Guid> { _ben.Id });
        _friends.Setup(m => m.GetFriendIds(_ben.Id)).Returns(new HashSet<Guid> { _anna.Id });
        _friends.Setup(m => m.GetFriendIds(_carl.Id)).Returns(new HashSet<Guid>());
        _notifications.Setup(m => m.Add(It.IsAny<NotificationDraft>())).Callback((NotificationDraft draft) => _told.Add(draft));

        var item = new Mock<BaseItem> { CallBase = true };
        item.Object.Id = _film;
        item.Object.Name = "Charade";
        item.Object.RunTimeTicks = TimeSpan.FromHours(2).Ticks;
        item.Setup(i => i.IsVisibleStandalone(It.IsAny<User>())).Returns((User user) => !_mayNotSee.Contains(user.Id));
        _library.Setup(m => m.GetItemById(_film)).Returns(item.Object);

        _live = new SyncPlayManager(NullLoggerFactory.Instance, _users.Object, _sessions.Object, _library.Object);
        _manager = new WatchTogetherManager(CreateDbContextFactory(), _live, _sessions.Object, _users.Object, _library.Object, _friends.Object, _notifications.Object, new Mock<ILocalizationManager>().Object, NullLogger<WatchTogetherManager>.Instance)
        {
            Clock = _clock
        };
    }

    [Fact]
    public async Task Stranger_SeesWhatItIsAbout_JoinsAndBecomesNobodysFriend()
    {
        var group = await StartAsync();
        await _manager.UpdateGroupAsync(_anna.Id, group, "Friday", WatchGroupBehindMode.CatchUp);
        var (_, invitation) = await _manager.CreateInvitationAsync(_anna.Id, group);

        var (opened, preview) = await _manager.OpenInvitationAsync(_carl.Id, invitation!.Code);
        Assert.Equal(WatchInvitationResult.Ok, opened);
        Assert.Equal("anna", preview!.InvitedBy);
        Assert.Equal("Friday", preview.Group.Name);
        Assert.Equal("Charade", preview.Group.ItemName);
        Assert.True(preview.Group.IsLive);
        Assert.False(preview.Group.IsJoined);
        Assert.False(preview.Group.HasInvitation);
        Assert.True(preview.CanWatch);
        // Looking is not joining
        Assert.Empty(await _manager.GetGroupsAsync(_carl.Id));

        var (joined, mine) = await _manager.JoinInvitationAsync(_carl.Id, invitation.Code);
        Assert.Equal(WatchInvitationResult.Ok, joined);
        Assert.True(mine!.IsJoined);
        Assert.Equal("anna", mine.InvitedBy);
        Assert.True(await _manager.ConnectAsync(Session(_carl), group));
        Assert.Contains(_carl.Id, _live.GetWatchGroup(group)!.ConnectedUsers);

        // Nothing but this group
        Assert.Single(await _manager.GetGroupsAsync(_carl.Id));
        Assert.Empty(_manager.GetPeople(_carl.Id));
        _friends.Verify(m => m.GetFriendIds(It.IsAny<Guid>()));
        _friends.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Code_IsLongRandomAndNotInTheDatabase()
    {
        var group = await StartAsync();
        var codes = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            codes.Add((await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code);
        }

        Assert.Equal(3, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches("^[A-Za-z0-9_-]{43}$", code));
        using var context = CreateDbContext();
        var saved = context.WatchGroupInvitations.ToList();
        Assert.Equal(3, saved.Count);
        Assert.All(saved, i => Assert.DoesNotContain(codes, code => i.CodeHash.Contains(code, StringComparison.OrdinalIgnoreCase)));
        // What stands in the database opens nothing
        Assert.Equal(WatchInvitationResult.NotValid, (await _manager.OpenInvitationAsync(_carl.Id, saved[0].CodeHash)).Result);
        Assert.Equal(WatchInvitationResult.NotValid, (await _manager.OpenInvitationAsync(_carl.Id, saved[0].Id.ToString())).Result);
    }

    [Fact]
    public async Task AfterADay_ItStopsWorking()
    {
        var group = await StartAsync();
        var code = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code;

        _clock.Now += TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1);
        Assert.Equal(WatchInvitationResult.Ok, (await _manager.OpenInvitationAsync(_carl.Id, code)).Result);
        Assert.Single((await _manager.GetInvitationsAsync(_anna.Id, group))!);
        Assert.True(Assert.Single(await _manager.GetGroupsAsync(_anna.Id)).HasInvitation);

        _clock.Now += TimeSpan.FromSeconds(1);
        await AssertDeadAsync(code);
        Assert.Empty((await _manager.GetInvitationsAsync(_anna.Id, group))!);
        Assert.False(Assert.Single(await _manager.GetGroupsAsync(_anna.Id)).HasInvitation);

        // The next one cleans up
        await _manager.CreateInvitationAsync(_anna.Id, group);
        using var context = CreateDbContext();
        Assert.Single(context.WatchGroupInvitations);
    }

    [Fact]
    public async Task EverybodyInTheGroup_CanSwitchItOff_NobodyElse()
    {
        var group = await StartAsync();
        var made = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!;
        var other = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!;

        // Ben was asked, but did not say yes
        foreach (var outsider in new[] { _carl, _ben })
        {
            Assert.Null(await _manager.GetInvitationsAsync(outsider.Id, group));
            Assert.Equal(WatchInvitationResult.NotValid, (await _manager.CreateInvitationAsync(outsider.Id, group)).Result);
            Assert.False(await _manager.RemoveInvitationAsync(outsider.Id, group, made.Id));
        }

        await _manager.ConnectAsync(Session(_ben), group);
        Assert.Equal("anna", (await _manager.GetInvitationsAsync(_ben.Id, group))![0].CreatedByName);
        Assert.True(await _manager.RemoveInvitationAsync(_ben.Id, group, made.Id));
        Assert.False(await _manager.RemoveInvitationAsync(_ben.Id, group, made.Id));

        await AssertDeadAsync(made.Code);
        Assert.Equal(WatchInvitationResult.Ok, (await _manager.OpenInvitationAsync(_carl.Id, other.Code)).Result);
    }

    [Fact]
    public async Task InviterLeaves_ItStopsWorking()
    {
        var group = await StartAsync();
        await _manager.ConnectAsync(Session(_ben), group);
        var code = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code;
        var bens = (await _manager.CreateInvitationAsync(_ben.Id, group)).Invitation!.Code;

        await _manager.LeaveAsync(_anna.Id, group);

        await AssertDeadAsync(code);
        Assert.Equal(WatchInvitationResult.Ok, (await _manager.OpenInvitationAsync(_carl.Id, bens)).Result);

        // and with the last one, the group
        await _manager.LeaveAsync(_ben.Id, group);
        await AssertDeadAsync(bens);
        using var context = CreateDbContext();
        Assert.Empty(context.WatchGroupInvitations);
    }

    [Fact]
    public async Task InviterIsDisabled_ItStopsWorking()
    {
        var group = await StartAsync();
        var code = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code;
        _anna.SetPermission(PermissionKind.IsDisabled, true);
        await AssertDeadAsync(code);
    }

    [Fact]
    public async Task Guessing_HasALimit_ForThatPersonOnly()
    {
        var group = await StartAsync();
        var code = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code;
        string?[] wrong = [null, string.Empty, "x", new string('A', 43), new string('A', 5000)];
        for (var i = 0; i < WatchTogetherManager.MaxTries; i++)
        {
            Assert.Equal(WatchInvitationResult.NotValid, (await _manager.OpenInvitationAsync(_carl.Id, wrong[i % wrong.Length])).Result);
        }

        // Even the right one does not help now, or guessing would still pay
        Assert.Equal(WatchInvitationResult.TooManyTries, (await _manager.OpenInvitationAsync(_carl.Id, code)).Result);
        Assert.Equal(WatchInvitationResult.TooManyTries, (await _manager.JoinInvitationAsync(_carl.Id, code)).Result);
        Assert.Equal(WatchInvitationResult.Ok, (await _manager.OpenInvitationAsync(_ben.Id, code)).Result);

        _clock.Now += WatchTogetherManager.TriesPeriod;
        Assert.Equal(WatchInvitationResult.Ok, (await _manager.JoinInvitationAsync(_carl.Id, code)).Result);
    }

    [Fact]
    public async Task WithoutTheLibrary_NobodyJoinsAndTheTitleStaysSecret()
    {
        var group = await StartAsync();
        var code = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code;
        _mayNotSee.Add(_carl.Id);

        var (result, preview) = await _manager.OpenInvitationAsync(_carl.Id, code);
        Assert.Equal(WatchInvitationResult.Ok, result);
        Assert.False(preview!.CanWatch);
        Assert.Null(preview.Group.ItemName);
        Assert.Null(preview.Group.ItemId);
        Assert.Equal(WatchInvitationResult.NoAccess, (await _manager.JoinInvitationAsync(_carl.Id, code)).Result);
        Assert.Empty(await _manager.GetGroupsAsync(_carl.Id));

        _mayNotSee.Clear();
        Assert.Equal(WatchInvitationResult.Ok, (await _manager.JoinInvitationAsync(_carl.Id, code)).Result);
    }

    [Fact]
    public async Task JoiningTwice_OrAfterBeingAsked_IsTheSameAsOnce()
    {
        var group = await StartAsync();
        var code = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code;

        // Ben has an ordinary invitation already
        await _manager.JoinInvitationAsync(_ben.Id, code);
        var (result, again) = await _manager.JoinInvitationAsync(_ben.Id, code);

        Assert.Equal(WatchInvitationResult.Ok, result);
        Assert.Equal(2, again!.Members.Count);
        Assert.All(again.Members, member => Assert.True(member.IsJoined));
        // and whoever made it can open it as well
        Assert.True((await _manager.OpenInvitationAsync(_anna.Id, code)).Preview!.Group.IsJoined);
    }

    [Fact]
    public async Task Inviter_HearsAboutIt_UnlessTheyWatchWithThem()
    {
        var group = await StartAsync();
        var code = (await _manager.CreateInvitationAsync(_anna.Id, group)).Invitation!.Code;
        await _manager.JoinInvitationAsync(_carl.Id, code);
        Assert.DoesNotContain(_told, draft => draft.Event == NotificationEvent.GroupJoined);

        _live.LeaveGroup(Session(_anna), new MediaBrowser.Controller.SyncPlay.Requests.LeaveGroupRequest(), CancellationToken.None);
        await _manager.JoinInvitationAsync(_ben.Id, code);
        var told = Assert.Single(_told, draft => draft.Event == NotificationEvent.GroupJoined);
        Assert.Equal([_anna.Id], told.UserIds);
        Assert.Equal(_ben.Id, told.ActorId);
    }

    [Fact]
    public async Task TooMany_AreRefused()
    {
        var group = await StartAsync();
        for (var i = 0; i < WatchTogetherManager.MaxInvitations; i++)
        {
            Assert.Equal(WatchInvitationResult.Ok, (await _manager.CreateInvitationAsync(_anna.Id, group)).Result);
        }

        Assert.Equal(WatchInvitationResult.TooMany, (await _manager.CreateInvitationAsync(_anna.Id, group)).Result);
        await _manager.RemoveInvitationAsync(_anna.Id, group, (await _manager.GetInvitationsAsync(_anna.Id, group))![0].Id);
        Assert.Equal(WatchInvitationResult.Ok, (await _manager.CreateInvitationAsync(_anna.Id, group)).Result);
    }

    [Fact]
    public async Task SomebodyWithoutFriends_CanStartAloneAndInvite()
    {
        var group = await _manager.CreateGroupAsync(_carl.Id, []);
        var code = (await _manager.CreateInvitationAsync(_carl.Id, group.Id)).Invitation!.Code;
        Assert.Equal(group.Id, (await _manager.CreateGroupAsync(_carl.Id, [])).Id);

        var (result, joined) = await _manager.JoinInvitationAsync(_ben.Id, code);
        Assert.Equal(WatchInvitationResult.Ok, result);
        Assert.False(joined!.IsLive);
        Assert.Equal(2, joined.Members.Count);
        // It is not the group of one any more
        Assert.NotEqual(group.Id, (await _manager.CreateGroupAsync(_carl.Id, [])).Id);
    }

    /// <summary>
    /// Anna watches the film, Ben is asked.
    /// </summary>
    private async Task<Guid> StartAsync()
    {
        var group = await _manager.CreateGroupAsync(_anna.Id, [_ben.Id]);
        var session = Session(_anna);
        await _manager.ConnectAsync(session, group.Id);
        _live.HandleRequest(session, new PlayGroupRequest([_film], 0, 0), CancellationToken.None);
        return group.Id;
    }

    private async Task AssertDeadAsync(string code)
    {
        Assert.Equal((WatchInvitationResult.NotValid, null), await _manager.OpenInvitationAsync(_carl.Id, code));
        Assert.Equal((WatchInvitationResult.NotValid, null), await _manager.JoinInvitationAsync(_carl.Id, code));
        Assert.Empty(await _manager.GetGroupsAsync(_carl.Id));
    }

    private SessionInfo Session(User user)
        => new(_sessions.Object, NullLogger.Instance) { Id = user.Username, UserId = user.Id, UserName = user.Username };

    private sealed class StoppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
