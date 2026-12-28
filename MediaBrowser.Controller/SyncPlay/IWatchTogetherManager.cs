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
    /// <returns>Whether the user is in the group.</returns>
    Task<bool> ConnectAsync(SessionInfo session, Guid groupId, bool resume = true);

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
}
