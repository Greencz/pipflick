using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// A reaction of somebody who is watching with the group.
/// </summary>
/// <param name="UserId">Who sent it.</param>
/// <param name="Reaction">What it is.</param>
public record WatchReactionDto(Guid UserId, WatchReaction Reaction);
