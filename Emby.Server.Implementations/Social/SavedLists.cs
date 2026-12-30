using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.Requests;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Social;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Social;

/// <summary>
/// Keeps the lists people make in the database.
/// </summary>
public sealed class SavedLists : ISavedLists, IDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IFriends _friends;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ISessionManager _sessionManager;
    private readonly INotifications _notifications;

    /// <summary>
    /// Initializes a new instance of the <see cref="SavedLists"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="friends">Who is friends with whom.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="notifications">What people should hear about.</param>
    public SavedLists(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        IFriends friends,
        IUserManager userManager,
        ILibraryManager libraryManager,
        ISessionManager sessionManager,
        INotifications notifications)
    {
        _dbProvider = dbProvider;
        _friends = friends;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _sessionManager = sessionManager;
        _notifications = notifications;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedListDto>> GetAsync(Guid userId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var lists = await context.SavedLists
                .AsNoTracking()
                .AsSplitQuery()
                .Include(i => i.Members)
                .Include(i => i.Items)
                .Include(i => i.Wishes)
                .Where(i => i.Members.Any(member => member.UserId.Equals(userId)))
                .ToListAsync()
                .ConfigureAwait(false);
            return lists
                .OrderByDescending(i => i.Items.Select(item => item.DateAdded).Concat(i.Wishes.Select(wish => wish.DateAdded)).Append(i.DateCreated).Max())
                .Select(i => ToDto(i, userId))
                .ToList();
        }
    }

    /// <inheritdoc />
    public async Task<SavedListDto> CreateAsync(Guid userId, string? name, IReadOnlyCollection<Guid> friendIds)
    {
        var list = new SavedList { Id = Guid.NewGuid(), Name = Clean(name), DateCreated = DateTime.UtcNow };
        list.Members.Add(new SavedListMember { UserId = userId, IsOwner = true });
        SetPeople(list, userId, friendIds);

        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            context.SavedLists.Add(list);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await NotifyAsync(list.Members.Select(i => i.UserId)).ConfigureAwait(false);
        return ToDto(list, userId);
    }

    /// <inheritdoc />
    public Task<bool> UpdateAsync(Guid userId, Guid listId, string? name, IReadOnlyCollection<Guid> friendIds)
        => ChangeAsync(userId, listId, (_, list, me) =>
        {
            if (!me.IsOwner)
            {
                return false;
            }

            list.Name = Clean(name);
            SetPeople(list, userId, friendIds);
            return true;
        });

    /// <inheritdoc />
    public Task<bool> DeleteAsync(Guid userId, Guid listId)
        => ChangeAsync(userId, listId, (context, list, me) =>
        {
            _notifications.Withdraw(NotificationTopics.List(listId), me.IsOwner ? null : [userId], true);
            if (me.IsOwner)
            {
                context.SavedLists.Remove(list);
            }
            else
            {
                list.Members.Remove(me);
            }

            return true;
        });

    /// <inheritdoc />
    public async Task<bool> AddItemAsync(Guid userId, Guid listId, Guid itemId)
    {
        if (_libraryManager.GetItemById<BaseItem>(itemId, userId) is not { } saved)
        {
            return false;
        }

        NotificationDraft? news = null;
        var isDone = await ChangeAsync(userId, listId, (_, list, _) =>
        {
            if (list.Items.All(i => !i.ItemId.Equals(itemId)))
            {
                list.Items.Add(new SavedListItem { ListId = listId, ItemId = itemId, AddedBy = userId, DateAdded = DateTime.UtcNow });
                news = GetNews(list, userId, saved.Name, itemId, member => _libraryManager.GetItemById<BaseItem>(itemId, member) is not null);
            }

            return true;
        }).ConfigureAwait(false);
        TellOthers(isDone, news);
        return isDone;
    }

    /// <inheritdoc />
    public Task<bool> RemoveItemAsync(Guid userId, Guid listId, Guid itemId)
        => ChangeAsync(userId, listId, (_, list, _) =>
        {
            if (list.Items.FirstOrDefault(i => i.ItemId.Equals(itemId)) is { } item)
            {
                list.Items.Remove(item);
            }

            return true;
        });

    /// <inheritdoc />
    public async Task<bool> AddWishAsync(Guid userId, Guid listId, MediaTitleDto title)
    {
        NotificationDraft? news = null;
        var isDone = await ChangeAsync(userId, listId, (_, list, _) =>
        {
            if (list.Wishes.All(i => i.Kind != title.Kind || i.ExternalId != title.ExternalId))
            {
                list.Wishes.Add(new SavedListWish
                {
                    ListId = listId,
                    Kind = title.Kind,
                    ExternalId = title.ExternalId,
                    Title = title.Title,
                    Year = title.Year,
                    PosterUrl = title.PosterUrl,
                    AddedBy = userId,
                    DateAdded = DateTime.UtcNow
                });
                news = GetNews(list, userId, title.Title, null, _ => true);
            }

            return true;
        }).ConfigureAwait(false);
        TellOthers(isDone, news);
        return isDone;
    }

    /// <inheritdoc />
    public Task<bool> RemoveWishAsync(Guid userId, Guid listId, MediaRequestKind kind, int externalId)
        => ChangeAsync(userId, listId, (_, list, _) =>
        {
            if (list.Wishes.FirstOrDefault(i => i.Kind == kind && i.ExternalId == externalId) is { } wish)
            {
                list.Wishes.Remove(wish);
            }

            return true;
        });

    /// <inheritdoc />
    public async Task FillWishesAsync(Func<IReadOnlyList<(MediaRequestKind Kind, int ExternalId)>, IReadOnlyDictionary<(MediaRequestKind Kind, int ExternalId), Guid>> find)
    {
        List<Guid> people = [];
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var wishes = await context.SavedListWishes.ToListAsync().ConfigureAwait(false);
                if (wishes.Count == 0)
                {
                    return;
                }

                var here = find(wishes.Select(i => (i.Kind, i.ExternalId)).Distinct().ToList());
                foreach (var wish in wishes.Where(i => here.ContainsKey((i.Kind, i.ExternalId))))
                {
                    var itemId = here[(wish.Kind, wish.ExternalId)];
                    if (!await context.Set<SavedListItem>().AnyAsync(i => i.ListId.Equals(wish.ListId) && i.ItemId.Equals(itemId)).ConfigureAwait(false))
                    {
                        // It keeps its place and who put it there
                        context.Set<SavedListItem>().Add(new SavedListItem { ListId = wish.ListId, ItemId = itemId, AddedBy = wish.AddedBy, DateAdded = wish.DateAdded });
                    }

                    context.SavedListWishes.Remove(wish);
                    people.AddRange(await context.Set<SavedListMember>().Where(i => i.ListId.Equals(wish.ListId)).Select(i => i.UserId).ToListAsync().ConfigureAwait(false));
                }

                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }

        if (people.Count > 0)
        {
            await NotifyAsync(people).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ReplaceItemAsync(Guid oldId, Guid newId)
    {
        List<Guid> people;
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var items = context.Set<SavedListItem>();
                var old = items.Where(i => i.ItemId.Equals(oldId));
                var lists = await old.Select(i => i.ListId).ToListAsync().ConfigureAwait(false);
                if (lists.Count == 0)
                {
                    return;
                }

                people = await context.Set<SavedListMember>().Where(i => lists.Contains(i.ListId)).Select(i => i.UserId).ToListAsync().ConfigureAwait(false);
                await old.Where(i => items.Any(other => other.ListId.Equals(i.ListId) && other.ItemId.Equals(newId))).ExecuteDeleteAsync().ConfigureAwait(false);
                await old.ExecuteUpdateAsync(i => i.SetProperty(item => item.ItemId, newId)).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }

        await NotifyAsync(people).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose() => _writeLock.Dispose();

    private static string? Clean(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>
    /// Only friends can be added, but those who are in it already can stay.
    /// </summary>
    private void SetPeople(SavedList list, Guid userId, IReadOnlyCollection<Guid> friendIds)
    {
        foreach (var member in list.Members.Where(i => !i.IsOwner && !friendIds.Contains(i.UserId)).ToList())
        {
            list.Members.Remove(member);
        }

        var friends = _friends.GetFriendIds(userId);
        foreach (var friend in friendIds.Distinct().Where(i => friends.Contains(i) && list.Members.All(member => !member.UserId.Equals(i))).ToList())
        {
            list.Members.Add(new SavedListMember { ListId = list.Id, UserId = friend });
        }
    }

    private async Task<bool> ChangeAsync(Guid userId, Guid listId, Func<JellyfinDbContext, SavedList, SavedListMember, bool> change)
    {
        List<Guid> people;
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var list = await context.SavedLists
                    .AsSplitQuery()
                    .Include(i => i.Members)
                    .Include(i => i.Items)
                    .Include(i => i.Wishes)
                    .FirstOrDefaultAsync(i => i.Id.Equals(listId))
                    .ConfigureAwait(false);
                if (list?.Members.FirstOrDefault(i => i.UserId.Equals(userId)) is not { } me)
                {
                    return false;
                }

                // Those who are taken out have to notice as well
                people = list.Members.Select(i => i.UserId).ToList();
                if (!change(context, list, me))
                {
                    return false;
                }

                people.AddRange(list.Members.Select(i => i.UserId));
                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }

        await NotifyAsync(people).ConfigureAwait(false);
        return true;
    }

    private void TellOthers(bool isDone, NotificationDraft? news)
    {
        // Only once it is saved
        if (isDone && news is not null)
        {
            _notifications.Add(news);
        }
    }

    private static NotificationDraft GetNews(SavedList list, Guid userId, string? title, Guid? pictureId, Func<Guid, bool> maySee)
        => new()
        {
            Kind = NotificationKind.List,
            Event = NotificationEvent.ListAdded,
            UserIds = list.Members.Select(i => i.UserId).Where(i => !i.Equals(userId) && maySee(i)).ToList(),
            Topic = NotificationTopics.List(list.Id),
            ActorId = userId,
            AddsUp = true,
            Details = new NotificationDetails { Title = title, PictureId = pictureId, Place = list.Name, TargetId = list.Id }
        };

    private SavedListDto ToDto(SavedList list, Guid userId)
        => new(
            list.Id,
            list.Name,
            list.Members.Any(i => i.IsOwner && i.UserId.Equals(userId)),
            list.Members
                .Select(i => new SavedListMemberDto(i.UserId, _userManager.GetUserById(i.UserId)?.Username ?? string.Empty, i.IsOwner))
                .OrderByDescending(i => i.IsOwner)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            list.Items.OrderByDescending(i => i.DateAdded).Select(i => i.ItemId).ToList(),
            list.Wishes.OrderByDescending(i => i.DateAdded).Select(i => new MediaTitleDto(i.Kind, i.ExternalId, i.Title, i.Year, i.PosterUrl)).ToList());

    private Task NotifyAsync(IEnumerable<Guid> userIds)
        => _sessionManager.SendMessageToUserSessions(userIds.Distinct().ToList(), SessionMessageType.Social, new SocialUpdate(SocialPart.Lists), CancellationToken.None);
}
