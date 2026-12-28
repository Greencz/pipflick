using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Somebody who sees and fills a <see cref="SavedList"/>.
/// </summary>
public class SavedListMember
{
    /// <summary>
    /// Gets or sets the id of the list.
    /// </summary>
    public Guid ListId { get; set; }

    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this person made the list, and so decides about its name and people.
    /// </summary>
    public bool IsOwner { get; set; }
}
