using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.SyncPlay;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// Keeps the groups of people who watch together in the database, and the live groups in step with them.
/// </summary>
public partial class WatchTogetherManager : BackgroundService, IWatchTogetherManager
{
    /// <summary>
    /// Whoever is this far into something has seen it.
    /// </summary>
    private const double FinishedShare = 0.95;

    /// <summary>
    /// With less than this on the device, the next hiccup of the connection stops the film.
    /// </summary>
    private const double LowBufferSeconds = 3;

    /// <summary>
    /// How many chat messages to hand out at once.
    /// </summary>
    private const int MaxMessages = 200;

    /// <summary>
    /// How many addresses a group keeps.
    /// </summary>
    private const int MaxLinks = 200;

    /// <summary>
    /// A conversion that is this close to the picture is what the picture waits for.
    /// </summary>
    private const double SlowConversionSeconds = 10;

    /// <summary>
    /// How long an address is kept after it left the queue. It is written down shortly before it is queued.
    /// </summary>
    private static readonly TimeSpan _keepLinksFor = TimeSpan.FromHours(1);

    /// <summary>
    /// How long an invitation stands in front of somebody by itself. Later it waits in the list of groups.
    /// </summary>
    internal static readonly TimeSpan NewInvitationPeriod = TimeSpan.FromHours(3);

    /// <summary>
    /// The longest running time that is believed.
    /// </summary>
    private static readonly long _longestLink = TimeSpan.FromHours(48).Ticks;

    private readonly Channel<WatchGroupSnapshot> _changes = Channel.CreateUnbounded<WatchGroupSnapshot>(new UnboundedChannelOptions { SingleReader = true });
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly ISyncPlayManager _syncPlayManager;
    private readonly ISessionManager _sessionManager;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IFriends _friends;
    private readonly INotifications _notifications;
    private readonly ILocalizationManager _localization;
    private readonly HashSet<string> _toldSessions = [];
    private readonly ILogger<WatchTogetherManager> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchTogetherManager"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="syncPlayManager">The manager of the live groups.</param>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="friends">Who is friends with whom.</param>
    /// <param name="notifications">What people should hear about.</param>
    /// <param name="localization">Instance of the <see cref="ILocalizationManager"/> interface.</param>
    /// <param name="logger">The logger.</param>
    public WatchTogetherManager(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        ISyncPlayManager syncPlayManager,
        ISessionManager sessionManager,
        IUserManager userManager,
        ILibraryManager libraryManager,
        IFriends friends,
        INotifications notifications,
        ILocalizationManager localization,
        ILogger<WatchTogetherManager> logger)
    {
        _dbProvider = dbProvider;
        _syncPlayManager = syncPlayManager;
        _sessionManager = sessionManager;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _friends = friends;
        _notifications = notifications;
        _localization = localization;
        _logger = logger;
        _syncPlayManager.WatchGroupChanged += OnWatchGroupChanged;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WatchGroupDto>> GetGroupsAsync(Guid userId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var groups = await WithDetails(context.WatchGroups)
                .AsNoTracking()
                .Where(group => group.Members.Any(member => member.UserId.Equals(userId)))
                .OrderByDescending(group => group.DateLastActivity)
                .ToListAsync()
                .ConfigureAwait(false);
            return groups.Select(group => ToDto(group, userId)).ToList();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<WatchPersonDto> GetPeople(Guid userId)
    {
        var friends = _friends.GetFriendIds(userId);
        var online = _sessionManager.Sessions.Where(session => session.IsActive).Select(session => session.UserId).ToHashSet();
        return _userManager.GetUsers()
            .Where(user => friends.Contains(user.Id) && !user.HasPermission(PermissionKind.IsDisabled) && user.SyncPlayAccess != SyncPlayUserAccessType.None)
            .Select(user => new WatchPersonDto { Id = user.Id, Name = user.Username, IsOnline = online.Contains(user.Id) })
            .OrderByDescending(person => person.IsOnline)
            .ThenBy(person => person.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    public Task<WatchGroupDto> CreateGroupAsync(Guid userId, IReadOnlyCollection<Guid> otherUserIds)
        => WriteAsync(async context =>
        {
            var people = GetAllowed(userId, otherUserIds);
            var everyone = people.Append(userId).ToHashSet();

            var mine = await WithDetails(context.WatchGroups)
                .Where(group => group.Members.Any(member => member.UserId.Equals(userId)))
                .ToListAsync()
                .ConfigureAwait(false);
            var group = mine
                .Where(i => i.Members.Count == everyone.Count && i.Members.All(member => everyone.Contains(member.UserId)))
                .MaxBy(i => i.DateLastActivity);

            if (group is null)
            {
                var now = DateTime.UtcNow;
                group = new WatchGroup { Id = Guid.NewGuid(), Queue = [], DateCreated = now, DateLastActivity = now };
                AddMember(group, userId, null);
                foreach (var person in people)
                {
                    AddMember(group, person, userId);
                }

                context.WatchGroups.Add(group);
            }
            else
            {
                group.Members.First(member => member.UserId.Equals(userId)).IsJoined = true;
                group.DateLastActivity = DateTime.UtcNow;

                // Asked once more, so it is a new invitation for those who never answered
                foreach (var member in group.Members.Where(member => !member.IsJoined))
                {
                    member.InvitedBy = userId;
                    member.DateAdded = Now;
                }
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
            await NotifyAsync(group).ConfigureAwait(false);
            TellInvited(group, userId, group.Members.Where(member => !member.IsJoined).Select(member => member.UserId).ToList());
            return ToDto(group, userId);
        });

    /// <inheritdoc />
    public Task<bool> InviteAsync(Guid userId, Guid groupId, IReadOnlyCollection<Guid> otherUserIds)
        => ChangeAsync(userId, groupId, true, (_, group, _) =>
        {
            var people = GetAllowed(userId, otherUserIds).Where(id => group.Members.All(member => !member.UserId.Equals(id))).ToList();
            foreach (var person in people)
            {
                AddMember(group, person, userId);
            }

            TellInvited(group, userId, people);
        });

    /// <inheritdoc />
    public Task<bool> UpdateGroupAsync(Guid userId, Guid groupId, string? name, WatchGroupBehindMode behindMode)
        => ChangeAsync(userId, groupId, true, (_, group, _) =>
        {
            group.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            group.BehindMode = behindMode;
        });

    /// <inheritdoc />
    public async Task<bool> ConnectAsync(SessionInfo session, Guid groupId, bool resume = true, string? tab = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        WatchGroupSetup? setup = null;
        var isMember = await ChangeAsync(session.UserId, groupId, false, (_, group, me) =>
        {
            me.IsJoined = true;
            setup = ToSetup(group);
            if (!resume)
            {
                setup = setup with { Queue = [] };
            }
        }).ConfigureAwait(false);

        if (isMember)
        {
            _notifications.Withdraw(NotificationTopics.Group(groupId), [session.UserId]);
            _notifications.Withdraw(NotificationTopics.Chat(groupId), [session.UserId]);
            _syncPlayManager.ConnectWatchGroup(session, setup!, tab, CancellationToken.None);
        }

        return isMember;
    }

    /// <inheritdoc />
    public Task<bool> LeaveAsync(Guid userId, Guid groupId)
        => ChangeAsync(userId, groupId, false, (context, group, me) =>
        {
            group.Members.Remove(me);
            context.WatchGroupMembers.Remove(me);
            context.WatchGroupInvitations.RemoveRange(group.Invitations.Where(invitation => invitation.CreatedBy.Equals(userId)).ToList());
            _notifications.Withdraw(NotificationTopics.Group(groupId), [userId], true);
            _notifications.Withdraw(NotificationTopics.Chat(groupId), [userId], true);
            _notifications.Withdraw(NotificationTopics.Joined(groupId), [userId], true);
            _notifications.Withdraw(NotificationTopics.Choice(groupId), [userId], true);
            _notifications.Withdraw(NotificationTopics.Plan(groupId), [userId], true);
            ForgetVotes(context, group, userId);
            if (group.Plan?.Answers.FirstOrDefault(answer => answer.UserId.Equals(userId)) is { } answer)
            {
                context.WatchPlanAnswers.Remove(answer);
            }

            // Nobody can watch together alone, but whoever still watches is not thrown out
            if (!group.Members.Any(member => member.IsJoined) || (group.Members.Count == 1 && _syncPlayManager.GetWatchGroup(groupId) is null))
            {
                // Whoever is left would wait for nobody
                CancelPlan(context, group, userId);
                context.WatchGroups.Remove(group);
                _notifications.Withdraw(NotificationTopics.Group(groupId), null, true);
                _notifications.Withdraw(NotificationTopics.Chat(groupId), null, true);
                _notifications.Withdraw(NotificationTopics.Joined(groupId), null, true);
                _notifications.Withdraw(NotificationTopics.Choice(groupId), null, true);
            }
        });

    /// <inheritdoc />
    public async Task<IReadOnlyList<WatchMessageDto>?> GetMessagesAsync(Guid userId, Guid groupId, long? beforeId, int limit)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            if (!await IsJoinedAsync(context, userId, groupId).ConfigureAwait(false))
            {
                return null;
            }

            var messages = await context.WatchGroupMessages
                .AsNoTracking()
                .Where(message => message.GroupId.Equals(groupId) && (beforeId == null || message.Id < beforeId))
                .OrderByDescending(message => message.Id)
                .Take(Math.Clamp(limit, 1, MaxMessages))
                .ToListAsync()
                .ConfigureAwait(false);
            messages.Reverse();
            return messages.Select(ToDto).ToList();
        }
    }

    /// <inheritdoc />
    public async Task<WatchMessageDto?> SendMessageAsync(Guid userId, Guid groupId, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            if (!await IsJoinedAsync(context, userId, groupId).ConfigureAwait(false))
            {
                return null;
            }

            var message = new WatchGroupMessage { GroupId = groupId, UserId = userId, Text = text.Trim(), DateCreated = DateTime.UtcNow };
            context.WatchGroupMessages.Add(message);
            await context.SaveChangesAsync().ConfigureAwait(false);

            var dto = ToDto(message);
            var readers = await context.WatchGroupMembers
                .Where(member => member.GroupId.Equals(groupId) && member.IsJoined)
                .Select(member => member.UserId)
                .ToListAsync()
                .ConfigureAwait(false);
            await _sessionManager.SendMessageToUserSessions(readers, SessionMessageType.WatchTogether, new WatchTogetherUpdate(groupId, null, dto), CancellationToken.None).ConfigureAwait(false);

            // Whoever watches with the group has the chat on the screen
            var watching = _syncPlayManager.GetWatchGroup(groupId)?.ConnectedUsers;
            _notifications.Add(new NotificationDraft
            {
                Kind = NotificationKind.Chat,
                Event = NotificationEvent.ChatMessage,
                UserIds = readers.Where(id => watching?.Contains(id) != true).ToList(),
                Topic = NotificationTopics.Chat(groupId),
                ActorId = userId,
                AddsUp = true,
                Details = new NotificationDetails
                {
                    Place = await context.WatchGroups.Where(i => i.Id.Equals(groupId)).Select(i => i.Name).FirstOrDefaultAsync().ConfigureAwait(false),
                    TargetId = groupId,
                    Text = dto.Text
                }
            });
            return dto;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WatchLinkDto>?> GetLinksAsync(Guid userId, Guid groupId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            if (!await IsJoinedAsync(context, userId, groupId).ConfigureAwait(false))
            {
                return null;
            }

            var links = await context.WatchGroupLinks
                .AsNoTracking()
                .Where(link => link.GroupId.Equals(groupId))
                .OrderBy(link => link.DateAdded)
                .ToListAsync()
                .ConfigureAwait(false);
            return links.Select(ToDto).ToList();
        }
    }

    /// <inheritdoc />
    public async Task<WatchLinkDto?> AddLinkAsync(Guid userId, Guid groupId, string url, WatchLinkKind kind, string? title, long? runTimeTicks)
    {
        if (!WatchLinkAddress.IsAllowed(url))
        {
            throw new ArgumentException("This is not an address that can be watched.", nameof(url));
        }

        WatchGroupLink? link = null;
        await ChangeAsync(userId, groupId, true, (context, group, _) =>
        {
            var queued = group.Queue.Concat(_syncPlayManager.GetWatchGroup(groupId)?.Queue ?? []).ToHashSet();
            var forgotten = group.Links.Where(old => !queued.Contains(old.Id) && old.DateAdded < DateTime.UtcNow - _keepLinksFor).ToList();
            context.WatchGroupLinks.RemoveRange(forgotten);
            if (group.Links.Count - forgotten.Count >= MaxLinks)
            {
                return;
            }

            link = new WatchGroupLink
            {
                Id = Guid.NewGuid(),
                GroupId = groupId,
                Url = url,
                Kind = kind,
                Title = GetLinkTitle(url, title),
                RunTimeTicks = IsRunTime(runTimeTicks) ? runTimeTicks : null,
                AddedBy = userId,
                DateAdded = DateTime.UtcNow
            };
            context.WatchGroupLinks.Add(link);
        }).ConfigureAwait(false);

        return link is null ? null : ToDto(link);
    }

    /// <inheritdoc />
    public Task<bool> SetLinkRunTimeAsync(Guid userId, Guid groupId, Guid linkId, long runTimeTicks)
        => ChangeAsync(userId, groupId, true, (_, group, _) =>
        {
            // The first one counts, nobody can cut an address short later
            if (group.Links.FirstOrDefault(link => link.Id.Equals(linkId)) is { RunTimeTicks: null } link && IsRunTime(runTimeTicks))
            {
                link.RunTimeTicks = runTimeTicks;
            }
        });

    private static bool IsRunTime(long? ticks) => ticks >= TimeSpan.TicksPerSecond && ticks <= _longestLink;

    /// <inheritdoc />
    public async Task<bool> ReportStatusAsync(SessionInfo session, WatchStatusDto status, bool isBehind, double bufferedSeconds, long? waitsForTicks = null, WatchDelayReason? knownReason = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(status);

        if (_syncPlayManager.GetWatchGroupId(session.Id) is not { } groupId
            || _syncPlayManager.GetWatchGroup(groupId) is not { } live)
        {
            return false;
        }

        status.UserId = session.UserId;
        status.DeviceName = session.DeviceName;
        var isConverted = session.PlayState?.PlayMethod is PlayMethod.Transcode or PlayMethod.DirectStream;
        status.Reason = knownReason ?? GetDelayReason(status.IsStalled, isBehind, bufferedSeconds, isConverted, session.TranscodingInfo, waitsForTicks ?? status.PositionTicks, session.NowPlayingItem?.RunTimeTicks);
        await _sessionManager.SendMessageToUserSessions(
            live.ConnectedUsers.ToList(),
            SessionMessageType.WatchTogether,
            new WatchTogetherUpdate(groupId, status),
            CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _syncPlayManager.WatchGroupChanged -= OnWatchGroupChanged;
        _writeLock.Dispose();
        _planSignal.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(SaveChangesAsync(stoppingToken), RunPlansAsync(stoppingToken));

    private async Task SaveChangesAsync(CancellationToken stoppingToken)
    {
        await foreach (var snapshot in _changes.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await SaveAsync(snapshot).ConfigureAwait(false);
                await TellLeftOutAsync(snapshot).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not save what group {GroupId} is watching", snapshot.GroupId);
            }
        }
    }

    /// <summary>
    /// Finds out what holds a device up. Internal for the tests.
    /// </summary>
    /// <param name="isStalled">Whether the picture stands still.</param>
    /// <param name="isBehind">Whether the device is behind the group.</param>
    /// <param name="bufferedSeconds">How many seconds of the film are already on the device.</param>
    /// <param name="isConverted">Whether the server converts the film for this device.</param>
    /// <param name="conversion">How far that is, or null while nothing came out of it.</param>
    /// <param name="neededTicks">The part of the film the device needs next.</param>
    /// <param name="runTimeTicks">The length of the film.</param>
    /// <returns>The reason.</returns>
    internal static WatchDelayReason GetDelayReason(bool isStalled, bool isBehind, double bufferedSeconds, bool isConverted, TranscodingInfo? conversion, long neededTicks, long? runTimeTicks)
    {
        if (!isStalled && !isBehind)
        {
            return WatchDelayReason.None;
        }

        if (bufferedSeconds >= LowBufferSeconds)
        {
            // Enough is there. Whoever still stands still has a slow device, the others are catching up.
            return isStalled ? WatchDelayReason.Device : WatchDelayReason.None;
        }

        if (!isConverted)
        {
            return WatchDelayReason.Connection;
        }

        if (conversion?.CompletionPercentage is not { } share)
        {
            return WatchDelayReason.Server;
        }

        // The conversion stops by itself when it is far enough ahead, so being close means it is slow
        if (share < 100 && runTimeTicks is { } length)
        {
            var aheadSeconds = TimeSpan.FromTicks((long)(length * share / 100) - neededTicks).TotalSeconds;
            if (aheadSeconds < SlowConversionSeconds)
            {
                return WatchDelayReason.Server;
            }
        }

        return WatchDelayReason.Connection;
    }

    private static Task<bool> IsJoinedAsync(JellyfinDbContext context, Guid userId, Guid groupId)
        => context.WatchGroupMembers.AnyAsync(member => member.GroupId.Equals(groupId) && member.UserId.Equals(userId) && member.IsJoined);

    private void AddMember(WatchGroup group, Guid userId, Guid? invitedBy)
    {
        var color = 0;
        while (group.Members.Any(member => member.Color == color))
        {
            color++;
        }

        group.Members.Add(new WatchGroupMember
        {
            GroupId = group.Id,
            UserId = userId,
            Color = color,
            IsJoined = invitedBy is null,
            InvitedBy = invitedBy,
            DateAdded = Now
        });
    }

    private void OnWatchGroupChanged(object? sender, WatchGroupSnapshot snapshot) => _changes.Writer.TryWrite(snapshot);

    /// <summary>
    /// Saves where a group is. Internal so tests can wait for it.
    /// </summary>
    /// <param name="snapshot">What the group is doing.</param>
    /// <returns>A task that ends when it is saved and the members were told.</returns>
    internal Task SaveAsync(WatchGroupSnapshot snapshot)
        => WriteAsync(async context =>
        {
            var group = await context.WatchGroups
                .Include(i => i.Members)
                .Include(i => i.Links)
                .Include(i => i.Plan)
                .AsSplitQuery()
                .FirstOrDefaultAsync(i => i.Id.Equals(snapshot.GroupId))
                .ConfigureAwait(false);
            if (group is null)
            {
                return false;
            }

            // An idle group has nothing to remember, what it watched before is still what it can continue
            if (!snapshot.IsIdle && snapshot.Queue.Count > 0)
            {
                var isNew = snapshot.PlayingIndex >= 0 && snapshot.PlayingIndex < snapshot.Queue.Count && !group.Queue.Contains(snapshot.Queue[snapshot.PlayingIndex]);
                group.Queue = snapshot.Queue.ToList();
                group.QueueAddedBy = snapshot.QueueAddedBy.ToList();
                group.PlayingIndex = Math.Max(snapshot.PlayingIndex, 0);
                group.PositionTicks = snapshot.PositionTicks;
                group.IsPlaying = snapshot.IsPlaying;
                group.DateLastActivity = DateTime.UtcNow;
                FinishPlan(context, group, isNew);
                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            if (!snapshot.IsRoutine)
            {
                await NotifyAsync(group).ConfigureAwait(false);
            }

            return true;
        });

    /// <summary>
    /// Only one change at a time, two people pressing the same button would otherwise make two groups.
    /// </summary>
    private async Task<T> WriteAsync<T>(Func<JellyfinDbContext, Task<T>> action)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                return await action(context).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private Task<bool> ChangeAsync(Guid userId, Guid groupId, bool onlyJoined, Action<JellyfinDbContext, WatchGroup, WatchGroupMember> change)
        => WriteAsync(async context =>
        {
            var group = await WithDetails(context.WatchGroups)
                .FirstOrDefaultAsync(i => i.Id.Equals(groupId))
                .ConfigureAwait(false);
            var me = group?.Members.FirstOrDefault(member => member.UserId.Equals(userId));
            if (group is null || me is null || (onlyJoined && !me.IsJoined))
            {
                return false;
            }

            var before = group.Members.Select(member => member.UserId).ToList();
            change(context, group, me);
            if (context.ChangeTracker.HasChanges())
            {
                await context.SaveChangesAsync().ConfigureAwait(false);
                _syncPlayManager.UpdateWatchGroup(ToSetup(group));
                await NotifyAsync(group, before).ConfigureAwait(false);
            }

            return true;
        });

    private List<Guid> GetAllowed(Guid userId, IReadOnlyCollection<Guid> userIds)
    {
        var allowed = GetPeople(userId).Select(person => person.Id).ToHashSet();
        return userIds.Distinct().Where(allowed.Contains).ToList();
    }

    private Task NotifyAsync(WatchGroup group, IEnumerable<Guid>? alsoTell = null)
        => _sessionManager.SendMessageToUserSessions(
            group.Members.Select(member => member.UserId).Concat(alsoTell ?? []).Distinct().ToList(),
            SessionMessageType.WatchTogether,
            new WatchTogetherUpdate(group.Id),
            CancellationToken.None);

    private void TellInvited(WatchGroup group, Guid userId, IReadOnlyCollection<Guid> people)
    {
        foreach (var person in people)
        {
            _notifications.Add(new NotificationDraft
            {
                Kind = NotificationKind.Group,
                Event = NotificationEvent.GroupInvited,
                UserIds = [person],
                Topic = NotificationTopics.Group(group.Id),
                ActorId = userId,
                Details = new NotificationDetails { Title = _syncPlayManager.GetWatchGroup(group.Id) is null ? null : ToDto(group, person).ItemName, Place = group.Name, TargetId = group.Id }
            });
        }
    }

    private string GetName(Guid userId) => _userManager.GetUserById(userId)?.Username ?? string.Empty;

    private WatchMessageDto ToDto(WatchGroupMessage message)
        => new(message.Id, message.UserId, GetName(message.UserId), message.Text, DateTime.SpecifyKind(message.DateCreated, DateTimeKind.Utc));

    private WatchGroupSetup ToSetup(WatchGroup group)
        => new(
            group.Id,
            group.Name ?? string.Join(", ", group.Members.OrderBy(member => member.Color).Select(member => GetName(member.UserId))),
            group.Members.Where(member => member.IsJoined).Select(member => member.UserId).ToHashSet(),
            group.BehindMode == WatchGroupBehindMode.PauseEveryone,
            group.Queue.ToList(),
            group.PlayingIndex,
            group.PositionTicks,
            group.IsPlaying)
        {
            QueueAddedBy = group.QueueAddedBy.ToList(),
            Links = group.Links
                .Select(link => new WatchGroupSetupLink(link.Id, link.RunTimeTicks, link.Kind == WatchLinkKind.YouTube, link.AddedBy))
                .ToList()
        };

    private static WatchLinkDto ToDto(WatchGroupLink link)
        => new(link.Id, link.Url, link.Kind, link.Title, link.RunTimeTicks, link.AddedBy);

    /// <summary>
    /// Another app only shows an empty group while the others watch an address, so it is told why, once.
    /// </summary>
    /// <param name="snapshot">What the group is doing.</param>
    /// <returns>A task.</returns>
    internal async Task TellLeftOutAsync(WatchGroupSnapshot snapshot)
    {
        if (snapshot.LeftOutSessions.Count == 0)
        {
            if (!snapshot.IsRoutine)
            {
                _toldSessions.Clear();
            }

            return;
        }

        foreach (var sessionId in snapshot.LeftOutSessions.Where(_toldSessions.Add))
        {
            await _sessionManager.SendMessageCommand(
                null,
                sessionId,
                new MessageCommand
                {
                    Header = _localization.GetLocalizedString("WatchTogetherLinkHeader"),
                    Text = _localization.GetLocalizedString("WatchTogetherLinkNotHere"),
                    TimeoutMs = 10000
                },
                CancellationToken.None).ConfigureAwait(false);
        }
    }

    private WatchGroupDto ToDto(WatchGroup group, Guid userId)
    {
        // Somebody who only opened an invitation is not in it yet
        var me = group.Members.FirstOrDefault(member => member.UserId.Equals(userId));
        var live = _syncPlayManager.GetWatchGroup(group.Id);
        var dto = new WatchGroupDto
        {
            Id = group.Id,
            Name = group.Name,
            BehindMode = group.BehindMode,
            IsJoined = me is { IsJoined: true },
            HasInvitation = me is { IsJoined: true } && group.Invitations.Any(invitation => invitation.DateExpires > Now),
            IsNewInvitation = me is { IsJoined: false } && me.DateAdded > Now - NewInvitationPeriod,
            InvitedBy = me?.InvitedBy is { } inviter ? GetName(inviter) : null,
            Plan = me is null ? null : ToPlanDto(group, userId),
            SuggestionCount = me is { IsJoined: true } ? group.Suggestions.Count(suggestion => ToDto(suggestion, userId) is not null) : 0,
            Members = group.Members
                .OrderBy(member => member.Color)
                .Select(member => new WatchGroupMemberDto
                {
                    UserId = member.UserId,
                    Name = GetName(member.UserId),
                    Color = member.Color,
                    IsJoined = member.IsJoined,
                    IsConnected = live is not null && live.ConnectedUsers.Contains(member.UserId),
                    IsWaitedFor = live is not null && live.WaitsFor.Contains(member.UserId)
                })
                .ToList()
        };

        var isLive = live is { IsIdle: false, ConnectedUsers.Count: > 0 };
        IReadOnlyList<Guid> queue = isLive ? live!.Queue : group.Queue.ToList();
        var index = isLive ? live!.PlayingIndex : group.PlayingIndex;
        if (index < 0 || index >= queue.Count)
        {
            return dto;
        }

        if (group.Links.FirstOrDefault(link => link.Id.Equals(queue[index])) is { } address)
        {
            var place = isLive ? live!.PositionTicks : group.PositionTicks;
            if (!isLive && address.RunTimeTicks is { } running && place > running * FinishedShare)
            {
                return dto;
            }

            dto.ItemId = address.Id;
            dto.ItemName = address.Title;
            dto.IsLink = true;
            dto.PositionTicks = place;
            dto.RunTimeTicks = address.RunTimeTicks ?? 0;
            dto.IsLive = isLive;
            dto.IsPaused = isLive && !live!.IsPlaying;
            return dto;
        }

        if (_libraryManager.GetItemById(queue[index]) is not { } item
            || _userManager.GetUserById(userId) is not { } user
            || !item.IsVisibleStandalone(user))
        {
            return dto;
        }

        var position = isLive ? live!.PositionTicks : group.PositionTicks;
        if (!isLive && item.RunTimeTicks is { } length && position > length * FinishedShare)
        {
            return dto;
        }

        dto.ItemId = item.Id;
        dto.ItemName = GetItemName(item);
        dto.PositionTicks = position;
        dto.RunTimeTicks = item.RunTimeTicks ?? 0;
        dto.IsLive = isLive;
        dto.IsPaused = isLive && !live!.IsPlaying;
        return dto;
    }
}
