using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// A film or series somebody does not want their friends to see they watched.
/// </summary>
public class HiddenTitle
{
    /// <summary>
    /// Gets or sets whose secret it is.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the film or series.
    /// </summary>
    public Guid ItemId { get; set; }
}
