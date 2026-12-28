using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Social;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Social;

/// <summary>
/// Keeps who is friends with whom in the database.
/// </summary>
public sealed class Friends : IFriends, IDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IUserManager _userManager;
    private readonly ISessionManager _sessionManager;
    private readonly INotifications _notifications;

    /// <summary>
    /// Initializes a new instance of the <see cref="Friends"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="notifications">What people should hear about.</param>
    public Friends(IDbContextFactory<JellyfinDbContext> dbProvider, IUserManager userManager, ISessionManager sessionManager, INotifications notifications)
    {
        _dbProvider = dbProvider;
        _userManager = userManager;
        _sessionManager = sessionManager;
        _notifications = notifications;
    }

    /// <inheritdoc />
    public IReadOnlyList<PersonDto> GetPeople(Guid userId)
    {
        Dictionary<Guid, FriendState> states;
        using (var context = _dbProvider.CreateDbContext())
        {
            states = Of(context, userId)
                .AsNoTracking()
                .AsEnumerable()
                .ToDictionary(i => i.UserId.Equals(userId) ? i.FriendId : i.UserId, i => GetState(i, userId));
        }

        var online = _sessionManager.Sessions.Where(i => i.IsActive).Select(i => i.UserId).ToHashSet();
        return _userManager.GetUsers()
            .Where(i => !i.Id.Equals(userId) && !i.HasPermission(PermissionKind.IsDisabled))
            .Select(i =>
            {
                var state = states.GetValueOrDefault(i.Id);
                return new PersonDto(i.Id, i.Username, state, state == FriendState.Friend && online.Contains(i.Id));
            })
            .OrderBy(i => i.State switch
            {
                FriendState.AskedYou => 0,
                FriendState.Friend => 1,
                FriendState.YouAsked => 2,
                _ => 3
            })
            .ThenByDescending(i => i.IsOnline)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlySet<Guid> GetFriendIds(Guid userId)
    {
        using var context = _dbProvider.CreateDbContext();
        return Of(context, userId)
            .Where(i => i.DateAccepted != null)
            .Select(i => i.UserId.Equals(userId) ? i.FriendId : i.UserId)
            .ToHashSet();
    }

    /// <inheritdoc />
    public async Task<bool> AddAsync(Guid userId, Guid otherId)
    {
        if (userId.Equals(otherId) || _userManager.GetUserById(otherId) is not { } other || other.HasPermission(PermissionKind.IsDisabled))
        {
            return false;
        }

        string? askedBy = null;
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var friendship = await Between(context, userId, otherId).ConfigureAwait(false);
                if (friendship is null)
                {
                    context.Friendships.Add(new Friendship { UserId = userId, FriendId = otherId, DateAsked = DateTime.UtcNow });
                    askedBy = _userManager.GetUserById(userId)?.Username;
                }
                else if (friendship.DateAccepted is null && friendship.FriendId.Equals(userId))
                {
                    friendship.DateAccepted = DateTime.UtcNow;
                }
                else
                {
                    return true;
                }

                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }

        // Saying yes is the answer to what stands at the bell
        _notifications.Withdraw(NotificationTopics.Friend(otherId), [userId]);
        _notifications.Add(new NotificationDraft
        {
            Kind = NotificationKind.Friend,
            Event = askedBy is null ? NotificationEvent.FriendAccepted : NotificationEvent.FriendAsked,
            UserIds = [otherId],
            Topic = NotificationTopics.Friend(userId),
            ActorId = userId
        });

        await NotifyAsync(userId, null).ConfigureAwait(false);
        await NotifyAsync(otherId, askedBy).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAsync(Guid userId, Guid otherId)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                if (await Between(context, userId, otherId).ConfigureAwait(false) is not { } friendship)
                {
                    return false;
                }

                context.Friendships.Remove(friendship);
                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }

        _notifications.Withdraw(NotificationTopics.Friend(otherId), [userId], true);
        _notifications.Withdraw(NotificationTopics.Friend(userId), [otherId], true);
        await NotifyAsync(userId, null).ConfigureAwait(false);
        await NotifyAsync(otherId, null).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public void Dispose() => _writeLock.Dispose();

    private static IQueryable<Friendship> Of(JellyfinDbContext context, Guid userId)
        => context.Friendships.Where(i => i.UserId.Equals(userId) || i.FriendId.Equals(userId));

    private static Task<Friendship?> Between(JellyfinDbContext context, Guid userId, Guid otherId)
        => Of(context, userId).FirstOrDefaultAsync(i => i.UserId.Equals(otherId) || i.FriendId.Equals(otherId));

    private static FriendState GetState(Friendship friendship, Guid userId)
    {
        if (friendship.DateAccepted is not null)
        {
            return FriendState.Friend;
        }

        return friendship.UserId.Equals(userId) ? FriendState.YouAsked : FriendState.AskedYou;
    }

    private Task NotifyAsync(Guid userId, string? askedBy)
        => _sessionManager.SendMessageToUserSessions([userId], SessionMessageType.Social, new SocialUpdate(SocialPart.Friends, askedBy), CancellationToken.None);
}
