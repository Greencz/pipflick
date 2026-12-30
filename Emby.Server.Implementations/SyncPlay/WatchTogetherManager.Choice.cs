using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.SyncPlay;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// Choosing what to watch: everybody suggests something and says what they would watch. The most votes win.
/// A title that somebody in the group may not see can't win, and that person never hears of it.
/// </summary>
public partial class WatchTogetherManager
{
    /// <summary>
    /// How many titles one person can suggest at the same time.
    /// </summary>
    internal const int MaxSuggestions = 5;

    /// <summary>
    /// How long a decision stands whatever happens. That is time enough to start the winner.
    /// </summary>
    internal static readonly TimeSpan DecisionPeriod = TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    public async Task<IReadOnlyList<WatchSuggestionDto>?> GetSuggestionsAsync(Guid userId, Guid groupId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var group = await FindJoinedAsync(context, userId, groupId, true).ConfigureAwait(false);
            if (group is null)
            {
                return null;
            }

            var leading = GetLeading(group);
            return group.Suggestions
                .Select(i => (Suggestion: i, Pick: ToDto(i, userId)))
                .Where(i => i.Pick is not null)
                .OrderBy(i => i.Suggestion.DateAdded)
                .Select(i => new WatchSuggestionDto(
                    i.Suggestion.Id,
                    i.Pick!,
                    i.Suggestion.SuggestedBy,
                    GetVoters(group, i.Suggestion),
                    CanWin(group, i.Suggestion),
                    leading.Contains(i.Suggestion),
                    i.Suggestion.DateWon is not null && CanWin(group, i.Suggestion)))
                .ToList();
        }
    }

    /// <inheritdoc />
    public Task<WatchSuggestionResult> SuggestAsync(Guid userId, Guid groupId, WatchPickRequest pick)
    {
        ArgumentNullException.ThrowIfNull(pick);
        return ChooseAsync(userId, groupId, WatchSuggestionResult.NotFound, (context, group) =>
        {
            if (!CanSuggest(pick, userId))
            {
                return WatchSuggestionResult.NotFound;
            }

            if (!CanAllWatch(pick.ItemId, GetJoined(group)))
            {
                return WatchSuggestionResult.NotForEverybody;
            }

            var isFirst = !group.Suggestions.Any(i => CanWin(group, i));
            var suggestion = group.Suggestions.FirstOrDefault(i => IsSame(i, pick));
            if (suggestion is null)
            {
                if (group.Suggestions.Count(i => i.SuggestedBy.Equals(userId)) >= MaxSuggestions)
                {
                    return WatchSuggestionResult.TooMany;
                }

                suggestion = new WatchGroupSuggestion { Id = Guid.NewGuid(), GroupId = groupId, SuggestedBy = userId, DateAdded = Now };
                Fill(suggestion, pick);
                context.WatchGroupSuggestions.Add(suggestion);
            }

            // Whoever suggests something would watch it, also when somebody else had the same idea before
            SetVote(context, suggestion, userId, true);
            Reopen(group);
            if (isFirst)
            {
                TellChoiceStarted(group, userId, ToDto(suggestion, userId));
            }

            return WatchSuggestionResult.Ok;
        });
    }

    /// <inheritdoc />
    public Task<bool> RemoveSuggestionAsync(Guid userId, Guid groupId, Guid suggestionId)
        => ChooseAsync(userId, groupId, false, (context, group) =>
        {
            if (group.Suggestions.FirstOrDefault(i => i.Id.Equals(suggestionId) && i.SuggestedBy.Equals(userId)) is not { } suggestion)
            {
                return false;
            }

            group.Suggestions.Remove(suggestion);
            context.WatchGroupSuggestions.Remove(suggestion);
            Reopen(group);
            if (group.Suggestions.Count == 0)
            {
                _notifications.Withdraw(NotificationTopics.Choice(groupId), null, true);
            }

            return true;
        });

    /// <inheritdoc />
    public Task<bool> VoteAsync(Guid userId, Guid groupId, Guid suggestionId, bool isWanted)
        => ChooseAsync(userId, groupId, false, (context, group) =>
        {
            if (group.Suggestions.FirstOrDefault(i => i.Id.Equals(suggestionId)) is not { } suggestion
                || ToDto(suggestion, userId) is null)
            {
                return false;
            }

            SetVote(context, suggestion, userId, isWanted);
            Reopen(group);
            _notifications.Withdraw(NotificationTopics.Choice(groupId), [userId]);
            return true;
        });

    /// <inheritdoc />
    public async Task<(bool IsMember, WatchPickDto? Winner)> DecideAsync(Guid userId, Guid groupId, IReadOnlyCollection<Guid> leadingIds)
    {
        ArgumentNullException.ThrowIfNull(leadingIds);
        return await ChooseAsync<(bool IsMember, WatchPickDto? Winner)>(userId, groupId, (false, null), (_, group) =>
        {
            // Two people can press the button at the same moment, and both should get the same title
            var winner = group.Suggestions.FirstOrDefault(i => i.DateWon is not null && CanWin(group, i));
            if (winner is null)
            {
                var leading = GetLeading(group);
                if (leading.Count == 0 || !leading.Select(i => i.Id).ToHashSet().SetEquals(leadingIds))
                {
                    return (true, null);
                }

                // A title that somebody who joined since then may not see no longer counts
                foreach (var old in group.Suggestions)
                {
                    old.DateWon = null;
                }

                winner = leading[RandomNumberGenerator.GetInt32(leading.Count)];
                winner.DateWon = Now;
            }

            return (true, ToDto(winner, userId));
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> FinishChoiceAsync(Guid userId, Guid groupId, bool isNext = false)
    {
        string? title = null;
        List<Guid> others = [];
        var isMember = await ChooseAsync(userId, groupId, false, (context, group) =>
        {
            // Without a decision there are votes that somebody still counts on
            if (group.Suggestions.FirstOrDefault(i => i.DateWon is not null) is { } winner)
            {
                title = isNext && CanWin(group, winner) ? ToDto(winner, userId)?.Name : null;
                others = GetJoined(group).Select(member => member.UserId).Where(id => !id.Equals(userId)).ToList();
                context.WatchGroupSuggestions.RemoveRange(group.Suggestions);
                _notifications.Withdraw(NotificationTopics.Choice(groupId), null, true);

                // The winner plays, or it comes after the film. If it was kept for the plan, that has a title by now
                if (group.Plan is { } plan && IsOpen(plan) && plan.StartsAt - Now <= RemindBefore)
                {
                    ForgetPlan(context, group);
                }
            }

            return true;
        }).ConfigureAwait(false);

        if (title is not null && others.Count > 0)
        {
            await _sessionManager.SendMessageToUserSessions(others, SessionMessageType.WatchTogether, new WatchTogetherUpdate(groupId, NextTitle: title), CancellationToken.None).ConfigureAwait(false);
        }

        return isMember;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>?> GetWatchableAsync(Guid userId, Guid groupId, IReadOnlyCollection<Guid> itemIds)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            // Also those who are only invited, because they can join before it starts
            var group = await FindJoinedAsync(context, userId, groupId, true).ConfigureAwait(false);
            return group is null ? null : itemIds.Distinct().Where(id => CanAllWatch(id, group.Members)).ToList();
        }
    }

    private static IEnumerable<WatchGroupMember> GetJoined(WatchGroup group) => group.Members.Where(member => member.IsJoined);

    /// <summary>
    /// Who would watch it. Somebody who can't see the group any more has no vote.
    /// </summary>
    private static List<Guid> GetVoters(WatchGroup group, WatchGroupSuggestion suggestion)
        => GetJoined(group).Select(member => member.UserId).Where(id => suggestion.Votes.Any(vote => vote.UserId.Equals(id))).ToList();

    /// <summary>
    /// Whatever changes later opens the vote again. Somebody who taps while the winner starts does not.
    /// </summary>
    private void Reopen(WatchGroup group)
    {
        foreach (var suggestion in group.Suggestions.Where(i => i.DateWon <= Now - DecisionPeriod))
        {
            suggestion.DateWon = null;
        }
    }

    private static void SetVote(JellyfinDbContext context, WatchGroupSuggestion suggestion, Guid userId, bool isWanted)
    {
        var vote = suggestion.Votes.FirstOrDefault(i => i.UserId.Equals(userId));
        if (isWanted && vote is null)
        {
            context.WatchGroupVotes.Add(new WatchGroupVote { SuggestionId = suggestion.Id, UserId = userId });
        }
        else if (!isWanted && vote is not null)
        {
            context.WatchGroupVotes.Remove(vote);
        }
    }

    /// <summary>
    /// Whoever leaves takes their votes along, and what they suggested unless somebody else wants it.
    /// </summary>
    private void ForgetVotes(JellyfinDbContext context, WatchGroup group, Guid userId)
    {
        foreach (var suggestion in group.Suggestions.ToList())
        {
            SetVote(context, suggestion, userId, false);
            if (suggestion.SuggestedBy.Equals(userId) && suggestion.Votes.All(vote => vote.UserId.Equals(userId)))
            {
                context.WatchGroupSuggestions.Remove(suggestion);
            }
        }

        Reopen(group);
    }

    private static Task<WatchGroup?> FindJoinedAsync(JellyfinDbContext context, Guid userId, Guid groupId, bool isReadOnly)
    {
        var groups = context.WatchGroups
            .Include(group => group.Members)
            .Include(group => group.Plan)
            .Include(group => group.Suggestions)
            .ThenInclude(suggestion => suggestion.Votes)
            .AsSplitQuery();
        return (isReadOnly ? groups.AsNoTracking() : groups)
            .FirstOrDefaultAsync(group => group.Id.Equals(groupId) && group.Members.Any(member => member.UserId.Equals(userId) && member.IsJoined));
    }

    private bool CanWin(WatchGroup group, WatchGroupSuggestion suggestion) => CanAllWatch(suggestion.ItemId, GetJoined(group));

    /// <summary>
    /// Finds the suggestions with the most votes. More than one is a tie, and none means that nobody wants anything.
    /// </summary>
    private List<WatchGroupSuggestion> GetLeading(WatchGroup group)
    {
        var counted = group.Suggestions
            .Where(i => CanWin(group, i))
            .Select(i => (Suggestion: i, GetVoters(group, i).Count))
            .Where(i => i.Count > 0)
            .ToList();
        return counted.Where(i => i.Count == counted.Max(other => other.Count)).Select(i => i.Suggestion).ToList();
    }

    /// <summary>
    /// Changes what a group votes about. The film that plays meanwhile does not notice.
    /// </summary>
    private Task<T> ChooseAsync<T>(Guid userId, Guid groupId, T notFound, Func<JellyfinDbContext, WatchGroup, T> change)
        => WriteAsync(async context =>
        {
            var group = await FindJoinedAsync(context, userId, groupId, false).ConfigureAwait(false);
            if (group is null)
            {
                return notFound;
            }

            var result = change(context, group);
            if (context.ChangeTracker.HasChanges())
            {
                await context.SaveChangesAsync().ConfigureAwait(false);
                await NotifyAsync(group).ConfigureAwait(false);
            }

            return result;
        });

    private void TellChoiceStarted(WatchGroup group, Guid userId, WatchPickDto? pick)
        => _notifications.Add(new NotificationDraft
        {
            Kind = NotificationKind.Group,
            Event = NotificationEvent.ChoiceStarted,
            UserIds = GetJoined(group).Select(member => member.UserId).ToList(),
            Topic = NotificationTopics.Choice(group.Id),
            ActorId = userId,
            Details = new NotificationDetails { Title = pick?.Name, PictureId = pick?.ItemId, Place = group.Name, TargetId = group.Id }
        });
}
