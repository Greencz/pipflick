using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.SyncPlay;

/// <summary>
/// Keeps the groups of people who watch together.
/// </summary>
public interface IWatchTogetherManager
{
    /// <summary>
    /// Gets the groups and invitations of a user, most recent first.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <returns>The groups.</returns>
    Task<IReadOnlyList<WatchGroupDto>> GetGroupsAsync(Guid userId);

    /// <summary>
    /// Gets the people a user can ask to watch together.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <returns>The people.</returns>
    IReadOnlyList<WatchPersonDto> GetPeople(Guid userId);

    /// <summary>
    /// Makes a group, or finds the one these people already have.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="otherUserIds">The ids of the people to invite.</param>
    /// <returns>The group.</returns>
    Task<WatchGroupDto> CreateGroupAsync(Guid userId, IReadOnlyCollection<Guid> otherUserIds);

    /// <summary>
    /// Invites more people to a group.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="otherUserIds">The ids of the people to invite.</param>
    /// <returns>Whether the user is in the group.</returns>
    Task<bool> InviteAsync(Guid userId, Guid groupId, IReadOnlyCollection<Guid> otherUserIds);

    /// <summary>
    /// Changes the settings of a group.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="name">The name, or null to call it after its members.</param>
    /// <param name="behindMode">What happens when somebody falls behind.</param>
    /// <returns>Whether the user is in the group.</returns>
    Task<bool> UpdateGroupAsync(Guid userId, Guid groupId, string? name, WatchGroupBehindMode behindMode);

    /// <summary>
    /// Starts watching with a group on one device. Accepts the invitation if there is one.
    /// </summary>
    /// <param name="session">The session of the device.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="resume">Whether to continue what the group watched last, if nobody is watching.</param>
    /// <param name="tab">The tab of the browser that watches from now on. Another one stops.</param>
    /// <returns>Whether the user is in the group.</returns>
    Task<bool> ConnectAsync(SessionInfo session, Guid groupId, bool resume = true, string? tab = null);

    /// <summary>
    /// Leaves a group for good, or declines the invitation.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>Whether the user was in the group.</returns>
    Task<bool> LeaveAsync(Guid userId, Guid groupId);

    /// <summary>
    /// Gets the chat of a group.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="beforeId">Only older messages than this one, or null for the latest.</param>
    /// <param name="limit">How many messages at most.</param>
    /// <returns>The messages, oldest first, or null when the user is not in the group.</returns>
    Task<IReadOnlyList<WatchMessageDto>?> GetMessagesAsync(Guid userId, Guid groupId, long? beforeId, int limit);

    /// <summary>
    /// Writes in the chat of a group.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="text">The text.</param>
    /// <returns>The message, or null when the user is not in the group.</returns>
    Task<WatchMessageDto?> SendMessageAsync(Guid userId, Guid groupId, string text);

    /// <summary>
    /// Tells the others who are watching where a device is, and what holds it up.
    /// </summary>
    /// <param name="session">The session of the device.</param>
    /// <param name="status">Where it is.</param>
    /// <param name="isBehind">Whether it is behind the group.</param>
    /// <param name="bufferedSeconds">How many seconds of the film are already on the device.</param>
    /// <param name="waitsForTicks">The part of the film the device waits for, when that is not where it is.</param>
    /// <param name="knownReason">What holds the device up, when its player knows it.</param>
    /// <returns>Whether the device is watching with a group.</returns>
    Task<bool> ReportStatusAsync(SessionInfo session, WatchStatusDto status, bool isBehind, double bufferedSeconds, long? waitsForTicks = null, WatchDelayReason? knownReason = null);

    /// <summary>
    /// Gets the addresses a group can play.
    /// </summary>
    /// <param name="userId">The id of the user who asks.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The addresses, or <c>null</c> if the user is not in the group.</returns>
    Task<IReadOnlyList<WatchLinkDto>?> GetLinksAsync(Guid userId, Guid groupId);

    /// <summary>
    /// Writes down an address, so that its id can go into the queue of the group.
    /// </summary>
    /// <param name="userId">The id of the user who adds it.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="url">The address, which has to pass <see cref="WatchLinkAddress.IsAllowed"/>.</param>
    /// <param name="kind">What plays it.</param>
    /// <param name="title">The title, if a browser knows it.</param>
    /// <param name="runTimeTicks">The running time, if a browser knows it.</param>
    /// <returns>The address, or <c>null</c> if the user is not in the group or the group has too many.</returns>
    Task<WatchLinkDto?> AddLinkAsync(Guid userId, Guid groupId, string url, WatchLinkKind kind, string? title, long? runTimeTicks);

    /// <summary>
    /// Fills in how long an address is, if nobody did yet.
    /// </summary>
    /// <param name="userId">The id of the user whose browser found out.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="linkId">The id of the address.</param>
    /// <param name="runTimeTicks">The running time.</param>
    /// <returns>Whether the user is in the group.</returns>
    Task<bool> SetLinkRunTimeAsync(Guid userId, Guid groupId, Guid linkId, long runTimeTicks);

    /// <summary>
    /// Gets the invitations to a group that still work.
    /// </summary>
    /// <param name="userId">The id of the user who asks.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The invitations, oldest first, or <c>null</c> if the user is not in the group.</returns>
    Task<IReadOnlyList<WatchInvitationDto>?> GetInvitationsAsync(Guid userId, Guid groupId);

    /// <summary>
    /// Makes an invitation with a code. Everybody with an account who has the code can join the group with it.
    /// </summary>
    /// <param name="userId">The id of the user who invites.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The invitation. <see cref="WatchInvitationResult.NotValid"/> if the user is not in the group.</returns>
    Task<(WatchInvitationResult Result, WatchNewInvitationDto? Invitation)> CreateInvitationAsync(Guid userId, Guid groupId);

    /// <summary>
    /// Switches an invitation off. Everybody in the group can do that.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="invitationId">The id of the invitation.</param>
    /// <returns>Whether there was such an invitation and the user is in the group.</returns>
    Task<bool> RemoveInvitationAsync(Guid userId, Guid groupId, Guid invitationId);

    /// <summary>
    /// Tells what an invitation is about, without joining.
    /// </summary>
    /// <param name="userId">The id of the user who got it.</param>
    /// <param name="code">The code.</param>
    /// <returns>What it is about, if it works.</returns>
    Task<(WatchInvitationResult Result, WatchInvitationPreviewDto? Preview)> OpenInvitationAsync(Guid userId, string? code);

    /// <summary>
    /// Joins a group with an invitation. Nobody becomes a friend of anybody by that.
    /// </summary>
    /// <param name="userId">The id of the user who got it.</param>
    /// <param name="code">The code.</param>
    /// <returns>The group, if it worked.</returns>
    Task<(WatchInvitationResult Result, WatchGroupDto? Group)> JoinInvitationAsync(Guid userId, string? code);

    /// <summary>
    /// Shows a reaction to everybody who is watching with the group of a device. It is not kept.
    /// </summary>
    /// <param name="session">The session of the device.</param>
    /// <param name="reaction">The reaction.</param>
    /// <returns>What became of it.</returns>
    Task<WatchReactionResult> SendReactionAsync(SessionInfo session, WatchReaction reaction);

    /// <summary>
    /// Gets what a group votes about, as far as a user may see it.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The suggestions, the oldest first, or null if the user is not in the group.</returns>
    Task<IReadOnlyList<WatchSuggestionDto>?> GetSuggestionsAsync(Guid userId, Guid groupId);

    /// <summary>
    /// Suggests something to watch. Whoever suggests it also votes for it.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="pick">What to watch.</param>
    /// <returns>What became of it.</returns>
    Task<WatchSuggestionResult> SuggestAsync(Guid userId, Guid groupId, WatchPickRequest pick);

    /// <summary>
    /// Takes a suggestion back. Everybody can only do that with their own.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="suggestionId">The id of the suggestion.</param>
    /// <returns>Whether there was such a suggestion of this user.</returns>
    Task<bool> RemoveSuggestionAsync(Guid userId, Guid groupId, Guid suggestionId);

    /// <summary>
    /// Says whether a user would watch a suggestion. Everybody can want as many as they like.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="suggestionId">The id of the suggestion.</param>
    /// <param name="isWanted">Whether they would watch it.</param>
    /// <returns>Whether there is such a suggestion for this user.</returns>
    Task<bool> VoteAsync(Guid userId, Guid groupId, Guid suggestionId, bool isWanted);

    /// <summary>
    /// Ends the vote. With a tie, chance decides. Whoever asks again gets the same answer until something changes.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="leadingIds">The suggestions that lead on the screen of the user, so that nothing wins that they did not see coming.</param>
    /// <returns>Whether the user is in the group, and what won. Nothing did if something else leads by now.</returns>
    Task<(bool IsMember, WatchPickDto? Winner)> DecideAsync(Guid userId, Guid groupId, IReadOnlyCollection<Guid> leadingIds);

    /// <summary>
    /// Clears the suggestions after the winner started.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="isNext">Whether it waits for the end of what plays. Nobody would see that, so the others are told.</param>
    /// <returns>Whether the user is in the group.</returns>
    Task<bool> FinishChoiceAsync(Guid userId, Guid groupId, bool isNext = false);

    /// <summary>
    /// Finds what everybody in a group may watch. It never says who may not.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="itemIds">The ids of titles from the library.</param>
    /// <returns>Those of the ids that are for everybody, or null if the user is not in the group.</returns>
    Task<IReadOnlyList<Guid>?> GetWatchableAsync(Guid userId, Guid groupId, IReadOnlyCollection<Guid> itemIds);

    /// <summary>
    /// Plans when a group meets, or changes that. The others are told, and reminded shortly before.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="startsAt">When it starts.</param>
    /// <param name="pick">What to watch, or null to choose until then.</param>
    /// <returns>What became of it.</returns>
    Task<WatchPlanResult> SetPlanAsync(Guid userId, Guid groupId, DateTime startsAt, WatchPickRequest? pick);

    /// <summary>
    /// Calls the plan of a group off. The others are told.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>Whether there was a plan.</returns>
    Task<bool> CancelPlanAsync(Guid userId, Guid groupId);

    /// <summary>
    /// Says whether a user comes. Whoever comes joins the group.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="isComing">Whether they come.</param>
    /// <returns>Whether there is a plan.</returns>
    Task<bool> AnswerPlanAsync(Guid userId, Guid groupId, bool isComing);
}
