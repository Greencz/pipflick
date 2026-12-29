#pragma warning disable CA2227 // Collection properties should be read only

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// People who watch together. A group stays until everyone has left it.
/// </summary>
public class WatchGroup
{
    /// <summary>
    /// Gets or sets the id of the group.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name somebody gave the group. Without one it is called after its members.
    /// </summary>
    [MaxLength(100)]
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets what happens when somebody falls behind.
    /// </summary>
    public WatchGroupBehindMode BehindMode { get; set; }

    /// <summary>
    /// Gets or sets the ids of the queued items.
    /// </summary>
    public required IList<Guid> Queue { get; set; }

    /// <summary>
    /// Gets or sets who added each item of the queue, in the same order. Empty when nobody knows.
    /// </summary>
    public IList<Guid> QueueAddedBy { get; set; } = [];

    /// <summary>
    /// Gets or sets the position of the current item in the queue.
    /// </summary>
    public int PlayingIndex { get; set; }

    /// <summary>
    /// Gets or sets where the group is in the current item.
    /// </summary>
    public long PositionTicks { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the group was playing rather than paused.
    /// </summary>
    public bool IsPlaying { get; set; }

    /// <summary>
    /// Gets or sets when the group was made.
    /// </summary>
    public DateTime DateCreated { get; set; }

    /// <summary>
    /// Gets or sets when the group last watched something.
    /// </summary>
    public DateTime DateLastActivity { get; set; }

    /// <summary>
    /// Gets the members and the people who were invited.
    /// </summary>
    public ICollection<WatchGroupMember> Members { get; } = [];

    /// <summary>
    /// Gets the addresses the group can play.
    /// </summary>
    public ICollection<WatchGroupLink> Links { get; } = [];

    /// <summary>
    /// Gets the invitations with a code.
    /// </summary>
    public ICollection<WatchGroupInvitation> Invitations { get; } = [];

    /// <summary>
    /// Gets what the members want to watch next.
    /// </summary>
    public ICollection<WatchGroupSuggestion> Suggestions { get; } = [];

    /// <summary>
    /// Gets or sets when the group meets next, or null.
    /// </summary>
    public WatchPlan? Plan { get; set; }
}
