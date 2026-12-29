using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.SyncPlay;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// Invitations with a code, for people who are not friends of anybody in the group.
/// </summary>
public partial class WatchTogetherManager
{
    /// <summary>
    /// How many invitations of a group can work at the same time.
    /// </summary>
    internal const int MaxInvitations = 10;

    /// <summary>
    /// How many wrong codes a person can try before they have to wait.
    /// </summary>
    internal const int MaxTries = 20;

    /// <summary>
    /// How many random bytes are in a code.
    /// </summary>
    private const int CodeBytes = 32;

    /// <summary>
    /// How long an invitation works: this evening, and still tomorrow for whoever saw it late.
    /// </summary>
    internal static readonly TimeSpan InvitationLifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// How long a wrong code counts.
    /// </summary>
    internal static readonly TimeSpan TriesPeriod = TimeSpan.FromMinutes(10);

    private readonly RecentTries _tries = new(MaxTries, TriesPeriod);

    /// <summary>
    /// Gets or sets the clock. For the tests.
    /// </summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    private DateTime Now => Clock.GetUtcNow().UtcDateTime;

    /// <inheritdoc />
    public async Task<IReadOnlyList<WatchInvitationDto>?> GetInvitationsAsync(Guid userId, Guid groupId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            if (!await IsJoinedAsync(context, userId, groupId).ConfigureAwait(false))
            {
                return null;
            }

            var now = Now;
            var invitations = await context.WatchGroupInvitations
                .AsNoTracking()
                .Where(i => i.GroupId.Equals(groupId) && i.DateExpires > now)
                .OrderBy(i => i.DateCreated)
                .ToListAsync()
                .ConfigureAwait(false);
            return invitations
                .Select(i => new WatchInvitationDto(i.Id, i.CreatedBy, GetName(i.CreatedBy), DateTime.SpecifyKind(i.DateExpires, DateTimeKind.Utc)))
                .ToList();
        }
    }

    /// <inheritdoc />
    public async Task<(WatchInvitationResult Result, WatchNewInvitationDto? Invitation)> CreateInvitationAsync(Guid userId, Guid groupId)
    {
        var result = WatchInvitationResult.NotValid;
        WatchNewInvitationDto? made = null;
        await ChangeAsync(userId, groupId, true, (context, group, _) =>
        {
            var now = Now;
            var expired = group.Invitations.Where(i => i.DateExpires <= now).ToList();
            context.WatchGroupInvitations.RemoveRange(expired);
            if (group.Invitations.Count - expired.Count >= MaxInvitations)
            {
                result = WatchInvitationResult.TooMany;
                return;
            }

            var code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(CodeBytes));
            var invitation = new WatchGroupInvitation
            {
                Id = Guid.NewGuid(),
                GroupId = groupId,
                CodeHash = Hash(code),
                CreatedBy = userId,
                DateCreated = now,
                DateExpires = now + InvitationLifetime
            };
            context.WatchGroupInvitations.Add(invitation);
            made = new WatchNewInvitationDto(invitation.Id, code, invitation.DateExpires);
            result = WatchInvitationResult.Ok;
        }).ConfigureAwait(false);

        return (result, made);
    }

    /// <inheritdoc />
    public async Task<bool> RemoveInvitationAsync(Guid userId, Guid groupId, Guid invitationId)
    {
        var isFound = false;
        await ChangeAsync(userId, groupId, true, (context, group, _) =>
        {
            if (group.Invitations.FirstOrDefault(i => i.Id.Equals(invitationId)) is { } invitation)
            {
                context.WatchGroupInvitations.Remove(invitation);
                isFound = true;
            }
        }).ConfigureAwait(false);
        return isFound;
    }

    /// <inheritdoc />
    public async Task<(WatchInvitationResult Result, WatchInvitationPreviewDto? Preview)> OpenInvitationAsync(Guid userId, string? code)
    {
        if (_tries.IsBlocked(userId, Now))
        {
            return (WatchInvitationResult.TooManyTries, null);
        }

        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            if (await FindInvitationAsync(context, userId, code).ConfigureAwait(false) is not { Group: { } group } invitation)
            {
                return (WatchInvitationResult.NotValid, null);
            }

            var dto = ToDto(group, userId);
            // Whoever holds the code may know what the group plans, before they are in it
            dto.Plan = ToPlanDto(group, userId);
            return (WatchInvitationResult.Ok, new WatchInvitationPreviewDto(
                GetName(invitation.CreatedBy),
                dto,
                CanWatch(group, userId),
                DateTime.SpecifyKind(invitation.DateExpires, DateTimeKind.Utc)));
        }
    }

    /// <inheritdoc />
    public async Task<(WatchInvitationResult Result, WatchGroupDto? Group)> JoinInvitationAsync(Guid userId, string? code)
    {
        if (_tries.IsBlocked(userId, Now))
        {
            return (WatchInvitationResult.TooManyTries, null);
        }

        return await WriteAsync<(WatchInvitationResult Result, WatchGroupDto? Group)>(async context =>
        {
            // Everything is looked up again, a lot can happen between opening it and joining
            if (await FindInvitationAsync(context, userId, code).ConfigureAwait(false) is not { Group: { } group } invitation)
            {
                return (WatchInvitationResult.NotValid, null);
            }

            if (!CanWatch(group, userId))
            {
                return (WatchInvitationResult.NoAccess, null);
            }

            var me = group.Members.FirstOrDefault(member => member.UserId.Equals(userId));
            if (me is not { IsJoined: true })
            {
                if (me is null)
                {
                    AddMember(group, userId, invitation.CreatedBy);
                    me = group.Members.First(member => member.UserId.Equals(userId));
                }

                me.IsJoined = true;
                await context.SaveChangesAsync().ConfigureAwait(false);
                _syncPlayManager.UpdateWatchGroup(ToSetup(group));
                await NotifyAsync(group).ConfigureAwait(false);
                _notifications.Withdraw(NotificationTopics.Group(group.Id), [userId]);
                TellJoined(group, userId, invitation.CreatedBy);
            }

            return (WatchInvitationResult.Ok, ToDto(group, userId));
        }).ConfigureAwait(false);
    }

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    /// <summary>
    /// Finds the invitation that belongs to a code, with its group. A wrong code counts as a try.
    /// </summary>
    private async Task<WatchGroupInvitation?> FindInvitationAsync(JellyfinDbContext context, Guid userId, string? code)
    {
        var now = Now;
        // Anything else can't be one, however long it is
        if (code?.Length == Base64Url.GetEncodedLength(CodeBytes))
        {
            var hash = Hash(code);
            var invitation = await context.WatchGroupInvitations
                .Include(i => i.Group!.Members)
                .Include(i => i.Group!.Links)
                .Include(i => i.Group!.Invitations)
                .Include(i => i.Group!.Plan)
                .ThenInclude(plan => plan!.Answers)
                .AsSplitQuery()
                .FirstOrDefaultAsync(i => i.CodeHash == hash)
                .ConfigureAwait(false);
            // It is the word of somebody in the group, so it ends when they leave or lose their account
            if (invitation is { Group: { } group }
                && invitation.DateExpires > now
                && group.Members.Any(member => member.UserId.Equals(invitation.CreatedBy) && member.IsJoined)
                && _userManager.GetUserById(invitation.CreatedBy) is { } creator
                && !creator.HasPermission(PermissionKind.IsDisabled))
            {
                return invitation;
            }
        }

        _tries.Add(userId, now);
        return null;
    }

    /// <summary>
    /// The same rule by which the live group lets people in: everything in its queue counts.
    /// </summary>
    private bool CanWatch(WatchGroup group, Guid userId)
        => _syncPlayManager.GetWatchGroup(group.Id) is not { } live
            || (_userManager.GetUserById(userId) is { } user
                && live.Queue.All(id => group.Links.Any(link => link.Id.Equals(id)) || _libraryManager.GetItemById(id)?.IsVisibleStandalone(user) == true));

    private void TellJoined(WatchGroup group, Guid userId, Guid inviter)
    {
        // Whoever is watching with them sees it anyway
        if (_syncPlayManager.GetWatchGroup(group.Id)?.ConnectedUsers.Contains(inviter) == true)
        {
            return;
        }

        _notifications.Add(new NotificationDraft
        {
            Kind = NotificationKind.Group,
            Event = NotificationEvent.GroupJoined,
            UserIds = [inviter],
            Topic = NotificationTopics.Joined(group.Id),
            ActorId = userId,
            AddsUp = true,
            Details = new NotificationDetails { Place = group.Name, TargetId = group.Id }
        });
    }
}
