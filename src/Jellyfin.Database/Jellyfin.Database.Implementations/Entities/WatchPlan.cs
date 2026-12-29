using System;
using System.Collections.Generic;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// When a <see cref="WatchGroup"/> meets to watch something. Without a title, the group still has to choose one.
/// </summary>
public class WatchPlan : WatchPick
{
    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the id of the group. It has one plan at a time.
    /// </summary>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the group.
    /// </summary>
    public WatchGroup? Group { get; set; }

    /// <summary>
    /// Gets or sets who made it.
    /// </summary>
    public Guid CreatedBy { get; set; }

    /// <summary>
    /// Gets or sets the moment it starts, in UTC. Each device shows it in its own time.
    /// </summary>
    public DateTime StartsAt { get; set; }

    /// <summary>
    /// Gets or sets when to remind everybody, or null once that is done.
    /// </summary>
    public DateTime? RemindAt { get; set; }

    /// <summary>
    /// Gets or sets when everybody was reminded.
    /// </summary>
    public DateTime? DateReminded { get; set; }

    /// <summary>
    /// Gets who comes and who does not.
    /// </summary>
    public ICollection<WatchPlanAnswer> Answers { get; } = [];
}
