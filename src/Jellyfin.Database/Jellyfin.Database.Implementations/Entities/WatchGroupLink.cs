using System;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// An address from the internet a <see cref="WatchGroup"/> watches. Its id stands in the queue like the id of a library item.
/// </summary>
public class WatchGroupLink
{
    /// <summary>
    /// The longest address.
    /// </summary>
    public const int MaxUrlLength = 2000;

    /// <summary>
    /// The longest title.
    /// </summary>
    public const int MaxTitleLength = 200;

    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the id of the group.
    /// </summary>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the group.
    /// </summary>
    public WatchGroup? Group { get; set; }

    /// <summary>
    /// Gets or sets the address. Only the browsers of the members open it, never the server.
    /// </summary>
    public required string Url { get; set; }

    /// <summary>
    /// Gets or sets what plays it.
    /// </summary>
    public WatchLinkKind Kind { get; set; }

    /// <summary>
    /// Gets or sets the title.
    /// </summary>
    public required string Title { get; set; }

    /// <summary>
    /// Gets or sets the running time, which is unknown until a browser reports it.
    /// </summary>
    public long? RunTimeTicks { get; set; }

    /// <summary>
    /// Gets or sets the id of the user who added it.
    /// </summary>
    public Guid AddedBy { get; set; }

    /// <summary>
    /// Gets or sets when it was added.
    /// </summary>
    public DateTime DateAdded { get; set; }
}
