using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Something a member of a <see cref="WatchGroup"/> wrote.
/// </summary>
public class WatchGroupMessage
{
    /// <summary>
    /// The longest text somebody can send.
    /// </summary>
    public const int MaxLength = 2000;

    /// <summary>
    /// Gets or sets the id. Later messages have higher ones.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets the id of the group.
    /// </summary>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the group.
    /// </summary>
    public WatchGroup? Group { get; set; }

    /// <summary>
    /// Gets or sets the id of the user who wrote it.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the user who wrote it.
    /// </summary>
    public User? User { get; set; }

    /// <summary>
    /// Gets or sets the text.
    /// </summary>
    public required string Text { get; set; }

    /// <summary>
    /// Gets or sets when it was sent.
    /// </summary>
    public DateTime DateCreated { get; set; }
}
