using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.SyncPlay;

/// <summary>
/// What a lasting group looks like, to start or change its live counterpart.
/// </summary>
/// <param name="GroupId">The id of the group.</param>
/// <param name="Name">The name of the group.</param>
/// <param name="Members">The ids of the users who may be in it.</param>
/// <param name="WaitsForEveryone">Whether the group pauses when somebody falls behind.</param>
/// <param name="Queue">The queued items.</param>
/// <param name="PlayingIndex">The position of the current item in the queue.</param>
/// <param name="PositionTicks">Where the group was in the current item.</param>
/// <param name="IsPlaying">Whether the group was playing rather than paused.</param>
public record WatchGroupSetup(
    Guid GroupId,
    string Name,
    IReadOnlySet<Guid> Members,
    bool WaitsForEveryone,
    IReadOnlyList<Guid> Queue,
    int PlayingIndex,
    long PositionTicks,
    bool IsPlaying)
{
    /// <summary>
    /// Gets who added each item of the queue, in the same order.
    /// </summary>
    public IReadOnlyList<Guid> QueueAddedBy { get; init; } = [];

    /// <summary>
    /// Gets the addresses the group can play.
    /// </summary>
    public IReadOnlyList<WatchGroupSetupLink> Links { get; init; } = [];
}
