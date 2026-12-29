using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Whether somebody comes to a <see cref="WatchPlan"/>.
/// </summary>
public class WatchPlanAnswer
{
    /// <summary>
    /// Gets or sets the id of the plan.
    /// </summary>
    public Guid PlanId { get; set; }

    /// <summary>
    /// Gets or sets the plan.
    /// </summary>
    public WatchPlan? Plan { get; set; }

    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the user.
    /// </summary>
    public User? User { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether they come.
    /// </summary>
    public bool IsComing { get; set; }
}
