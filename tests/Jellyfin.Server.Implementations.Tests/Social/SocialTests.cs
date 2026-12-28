using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Social;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Requests;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Social;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Social;

public sealed class SocialTests : SqliteDbTestFixture
{
    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly User _carl = new("carl", "provider", "provider");
    private readonly Guid _film = Guid.NewGuid();
    private readonly Guid _series = Guid.NewGuid();
    private readonly List<(Guid User, SocialUpdate Update)> _told = [];
    private readonly Mock<INotifications> _notifications = new();
    private readonly Friends _friends;
    private readonly SavedLists _lists;

    public SocialTests()
    {
        var everyone = new[] { _anna, _ben, _carl };
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(everyone);
            context.SaveChanges();
        }

        var users = new Mock<IUserManager>();
        users.Setup(m => m.GetUsers()).Returns(everyone);
        users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => everyone.FirstOrDefault(user => user.Id.Equals(id)));
        var sessions = new Mock<ISessionManager>();
        sessions.Setup(m => m.Sessions).Returns([]);
        sessions
            .Setup(m => m.SendMessageToUserSessions(It.IsAny<List<Guid>>(), SessionMessageType.Social, It.IsAny<SocialUpdate>(), It.IsAny<CancellationToken>()))
            .Callback((List<Guid> to, SessionMessageType _, SocialUpdate update, CancellationToken _) => _told.AddRange(to.Select(i => (i, update))))
            .Returns(Task.CompletedTask);
        var library = new Mock<ILibraryManager>();
        library.Setup(m => m.GetItemById<BaseItem>(It.IsIn(_film, _series), It.IsAny<Guid>())).Returns(new Movie());

        _friends = new Friends(CreateDbContextFactory(), users.Object, sessions.Object, _notifications.Object);
        _lists = new SavedLists(CreateDbContextFactory(), _friends, users.Object, library.Object, sessions.Object, _notifications.Object);
    }

    [Fact]
    public async Task Add_NeedsBothOfThem()
    {
        Assert.True(await _friends.AddAsync(_anna.Id, _ben.Id));
        Assert.Equal((_ben.Id, new SocialUpdate(SocialPart.Friends, "anna")), _told[^1]);

        // Asking twice is not a yes
        Assert.True(await _friends.AddAsync(_anna.Id, _ben.Id));
        Assert.Empty(_friends.GetFriendIds(_anna.Id));
        Assert.Equal(FriendState.YouAsked, StateOf(_anna, _ben));
        Assert.Equal(FriendState.AskedYou, StateOf(_ben, _anna));
        Assert.Equal(FriendState.None, StateOf(_carl, _anna));

        Assert.True(await _friends.AddAsync(_ben.Id, _anna.Id));
        Assert.Equal([_ben.Id], _friends.GetFriendIds(_anna.Id));
        Assert.Equal([_anna.Id], _friends.GetFriendIds(_ben.Id));
        Assert.Equal(["ben", "carl"], _friends.GetPeople(_anna.Id).Select(i => i.Name));

        Assert.True(await _friends.RemoveAsync(_anna.Id, _ben.Id));
        Assert.False(await _friends.RemoveAsync(_ben.Id, _anna.Id));
        Assert.Empty(_friends.GetFriendIds(_ben.Id));
        Assert.False(await _friends.AddAsync(_anna.Id, _anna.Id));
        Assert.False(await _friends.AddAsync(_anna.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task Lists_AreFilledTogetherWithFriendsOnly()
    {
        await BeFriends(_anna, _ben);
        var list = await _lists.CreateAsync(_anna.Id, "  ", [_ben.Id, _carl.Id]);
        Assert.Null(list.Name);
        Assert.Equal(["anna", "ben"], list.Members.Select(i => i.Name));
        Assert.Empty(await _lists.GetAsync(_carl.Id));

        Assert.True(await _lists.AddItemAsync(_ben.Id, list.Id, _film));
        Assert.True(await _lists.AddItemAsync(_anna.Id, list.Id, _film));
        Assert.True(await _lists.AddItemAsync(_anna.Id, list.Id, _series));
        Assert.False(await _lists.AddItemAsync(_anna.Id, list.Id, Guid.NewGuid()));
        Assert.False(await _lists.AddItemAsync(_carl.Id, list.Id, _film));
        Assert.Equal([_series, _film], Assert.Single(await _lists.GetAsync(_ben.Id)).ItemIds);

        Assert.True(await _lists.RemoveItemAsync(_ben.Id, list.Id, _series));
        Assert.Equal([_film], Assert.Single(await _lists.GetAsync(_anna.Id)).ItemIds);
    }

    [Fact]
    public async Task Wish_BecomesTheFilmOnceItIsHere()
    {
        await BeFriends(_anna, _ben);
        var list = await _lists.CreateAsync(_anna.Id, "Soon", [_ben.Id]);
        var metropolis = new MediaTitleDto(MediaRequestKind.Movie, 19, "Metropolis", 1927, null);
        var severance = new MediaTitleDto(MediaRequestKind.Series, 371980, "Severance", 2022, null);
        Assert.False(await _lists.AddWishAsync(_carl.Id, list.Id, metropolis));
        Assert.True(await _lists.AddWishAsync(_ben.Id, list.Id, metropolis));
        Assert.True(await _lists.AddWishAsync(_anna.Id, list.Id, metropolis));
        Assert.True(await _lists.AddWishAsync(_anna.Id, list.Id, severance));
        Assert.Equal([severance, metropolis], Assert.Single(await _lists.GetAsync(_ben.Id)).Wishes);

        await _lists.FillWishesAsync(_ => new Dictionary<(MediaRequestKind Kind, int ExternalId), Guid>());
        Assert.Equal(2, Assert.Single(await _lists.GetAsync(_ben.Id)).Wishes.Count);

        _told.Clear();
        await _lists.FillWishesAsync(_ => new Dictionary<(MediaRequestKind Kind, int ExternalId), Guid> { [(MediaRequestKind.Movie, 19)] = _film });
        var filled = Assert.Single(await _lists.GetAsync(_anna.Id));
        Assert.Equal([_film], filled.ItemIds);
        Assert.Equal([severance], filled.Wishes);
        Assert.Equal(new[] { _anna.Id, _ben.Id }.Order(), _told.Select(i => i.User).Order());

        Assert.False(await _lists.RemoveWishAsync(_carl.Id, list.Id, MediaRequestKind.Series, 371980));
        Assert.True(await _lists.RemoveWishAsync(_ben.Id, list.Id, MediaRequestKind.Series, 371980));
        Assert.Empty(Assert.Single(await _lists.GetAsync(_anna.Id)).Wishes);
    }

    [Fact]
    public async Task Lists_OnlyTheOwnerDecides()
    {
        await BeFriends(_anna, _ben);
        var list = await _lists.CreateAsync(_anna.Id, "Scary", [_ben.Id]);
        Assert.False(await _lists.UpdateAsync(_ben.Id, list.Id, "Mine", []));

        // Whoever is in it can stay without being a friend any more
        await _friends.RemoveAsync(_anna.Id, _ben.Id);
        Assert.True(await _lists.UpdateAsync(_anna.Id, list.Id, "Very scary", [_ben.Id]));
        Assert.Equal("Very scary", Assert.Single(await _lists.GetAsync(_ben.Id)).Name);

        _told.Clear();
        Assert.True(await _lists.UpdateAsync(_anna.Id, list.Id, "Very scary", []));
        Assert.Contains(_ben.Id, _told.Select(i => i.User));
        Assert.Empty(await _lists.GetAsync(_ben.Id));
    }

    [Fact]
    public async Task Lists_Delete_LeavesOrDeletesForEverybody()
    {
        await BeFriends(_anna, _ben);
        var list = await _lists.CreateAsync(_anna.Id, null, [_ben.Id]);
        await _lists.AddItemAsync(_anna.Id, list.Id, _film);

        Assert.True(await _lists.DeleteAsync(_ben.Id, list.Id));
        Assert.Empty(await _lists.GetAsync(_ben.Id));
        Assert.Single(await _lists.GetAsync(_anna.Id));

        Assert.True(await _lists.DeleteAsync(_anna.Id, list.Id));
        Assert.False(await _lists.DeleteAsync(_anna.Id, list.Id));
        using var context = CreateDbContext();
        Assert.Empty(context.SavedLists);
        Assert.Empty(context.Set<SavedListItem>());
    }

    protected override void Dispose(bool disposing)
    {
        _friends.Dispose();
        _lists.Dispose();
        base.Dispose(disposing);
    }

    private async Task BeFriends(User one, User other)
    {
        await _friends.AddAsync(one.Id, other.Id);
        await _friends.AddAsync(other.Id, one.Id);
    }

    private FriendState StateOf(User user, User other) => _friends.GetPeople(user.Id).Single(i => i.Id.Equals(other.Id)).State;
}
