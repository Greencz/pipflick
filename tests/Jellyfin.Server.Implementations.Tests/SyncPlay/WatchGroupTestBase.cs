using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.SyncPlay;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

/// <summary>
/// Four friends, a few films, and a clock that stands still.
/// </summary>
public abstract class WatchGroupTestBase : SqliteDbTestFixture
{
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<IUserManager> _users = new();
    private readonly Mock<IFriends> _friends = new();
    private readonly Mock<INotifications> _notifications = new();

    protected WatchGroupTestBase()
    {
        var everyone = new[] { Anna, Ben, Carl, Dora };
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(everyone);
            context.SaveChanges();
        }

        _users.Setup(m => m.GetUsers()).Returns(everyone);
        _users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => everyone.FirstOrDefault(user => user.Id.Equals(id)));
        _sessions.Setup(m => m.Sessions).Returns([]);
        _sessions
            .Setup(m => m.SendMessageToUserSessions(It.IsAny<List<Guid>>(), SessionMessageType.WatchTogether, It.IsAny<WatchTogetherUpdate>(), It.IsAny<CancellationToken>()))
            .Callback((List<Guid> people, SessionMessageType _, WatchTogetherUpdate update, CancellationToken _) => Sent.Add((people, update)))
            .Returns(Task.CompletedTask);
        _friends.Setup(m => m.GetFriendIds(It.IsAny<Guid>())).Returns(everyone.Select(user => user.Id).ToHashSet());
        _notifications.Setup(m => m.Add(It.IsAny<NotificationDraft>())).Callback((NotificationDraft draft) => Told.Add(draft));
        _notifications
            .Setup(m => m.Withdraw(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<bool>()))
            .Callback((string topic, IReadOnlyCollection<Guid>? users, bool isGone) =>
            {
                Withdrawn.Add(topic);
                if (isGone)
                {
                    Gone.AddRange((users ?? []).Select(user => (topic, user)));
                }
            });
        Charade = AddFilm("Charade");
        Metropolis = AddFilm("Metropolis");
        Sintel = AddFilm("Sintel");

        Live = new SyncPlayManager(NullLoggerFactory.Instance, _users.Object, _sessions.Object, _library.Object);
        Manager = StartManager();
    }

    protected User Anna { get; } = new("anna", "provider", "provider");

    protected User Ben { get; } = new("ben", "provider", "provider");

    protected User Carl { get; } = new("carl", "provider", "provider");

    protected User Dora { get; } = new("dora", "provider", "provider");

    protected Guid Charade { get; }

    protected Guid Metropolis { get; }

    protected Guid Sintel { get; }

    /// <summary>
    /// Gets who may not see what.
    /// </summary>
    protected HashSet<(Guid UserId, Guid ItemId)> Hidden { get; } = [];

    protected List<NotificationDraft> Told { get; } = [];

    protected List<string> Withdrawn { get; } = [];

    /// <summary>
    /// Gets what does not even stay in the bell as read.
    /// </summary>
    protected List<(string Topic, Guid UserId)> Gone { get; } = [];

    protected List<(List<Guid> People, WatchTogetherUpdate Update)> Sent { get; } = [];

    protected StoppedClock Clock { get; } = new();

    protected SyncPlayManager Live { get; }

    protected WatchTogetherManager Manager { get; private set; }

    protected INotifications Notifications => _notifications.Object;

    protected void DeleteFilm(Guid id) => _library.Setup(m => m.GetItemById(id)).Returns((BaseItem?)null);

    protected void RestartManager()
    {
        Manager.Dispose();
        Manager = StartManager();
    }

    protected SessionInfo Session(User user)
        => new(_sessions.Object, NullLogger.Instance) { Id = user.Username, UserId = user.Id, UserName = user.Username };

    /// <summary>
    /// Makes a group in which everybody is.
    /// </summary>
    protected async Task<Guid> MakeGroupAsync(User first, params User[] others)
    {
        var group = await Manager.CreateGroupAsync(first.Id, others.Select(user => user.Id).ToList());
        foreach (var user in others)
        {
            await Manager.ConnectAsync(Session(user), group.Id);
            Live.LeaveGroup(Session(user), new MediaBrowser.Controller.SyncPlay.Requests.LeaveGroupRequest(), CancellationToken.None);
        }

        Told.Clear();
        Sent.Clear();
        return group.Id;
    }

    protected override void Dispose(bool disposing)
    {
        Manager.Dispose();
        Live.Dispose();
        base.Dispose(disposing);
    }

    private Guid AddFilm(string name)
    {
        var id = Guid.NewGuid();
        var item = new Mock<Video> { CallBase = true };
        item.Object.Id = id;
        item.Object.Name = name;
        item.Object.RunTimeTicks = TimeSpan.FromHours(2).Ticks;
        item.Setup(i => i.IsVisibleStandalone(It.IsAny<User>())).Returns((User user) => !Hidden.Contains((user.Id, id)));
        _library.Setup(m => m.GetItemById(id)).Returns(item.Object);
        return id;
    }

    private WatchTogetherManager StartManager()
        => new(CreateDbContextFactory(), Live, _sessions.Object, _users.Object, _library.Object, _friends.Object, _notifications.Object, new Mock<ILocalizationManager>().Object, NullLogger<WatchTogetherManager>.Instance)
        {
            Clock = Clock
        };

    protected sealed class StoppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
