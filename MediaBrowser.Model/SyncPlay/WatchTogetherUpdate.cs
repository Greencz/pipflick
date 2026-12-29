using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Tells a client that one of its groups changed, so it can ask for the new state, where somebody is in the film, what somebody wrote, how somebody reacts, or what comes next.
/// </summary>
/// <param name="GroupId">The id of the group.</param>
/// <param name="Status">Where a device is, or null when this is about something else.</param>
/// <param name="Message">A new chat message, or null when this is about something else.</param>
/// <param name="Reaction">A reaction, or null when this is about something else.</param>
/// <param name="NextTitle">What the group chose to watch after this, or null when this is about something else.</param>
public record WatchTogetherUpdate(Guid GroupId, WatchStatusDto? Status = null, WatchMessageDto? Message = null, WatchReactionDto? Reaction = null, string? NextTitle = null);
