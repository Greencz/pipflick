using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.SyncPlay;

/// <summary>
/// What a lasting group is doing right now.
/// </summary>
/// <param name="GroupId">The id of the group.</param>
/// <param name="ConnectedUsers">The ids of the users who are watching.</param>
/// <param name="Queue">The queued items.</param>
/// <param name="PlayingIndex">The position of the current item in the queue.</param>
/// <param name="PositionTicks">Where the group is in the current item.</param>
/// <param name="IsPlaying">Whether the group is playing, or about to.</param>
/// <param name="IsIdle">Whether nothing is playing or paused.</param>
/// <param name="IsRoutine">Whether only the position moved on.</param>
public record WatchGroupSnapshot(
    Guid GroupId,
    IReadOnlySet<Guid> ConnectedUsers,
    IReadOnlyList<Guid> Queue,
    int PlayingIndex,
    long PositionTicks,
    bool IsPlaying,
    bool IsIdle,
    bool IsRoutine)
{
    /// <summary>
    /// Gets who added each item of the queue, in the same order.
    /// </summary>
    public IReadOnlyList<Guid> QueueAddedBy { get; init; } = [];

    /// <summary>
    /// Gets the ids of the sessions whose app can't play what the group watches now.
    /// </summary>
    public IReadOnlyList<string> LeftOutSessions { get; init; } = [];

    /// <summary>
    /// Gets the ids of the users the group stands still for right now.
    /// </summary>
    public IReadOnlySet<Guid> WaitsFor { get; init; } = new HashSet<Guid>();
}
