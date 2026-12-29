using System;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Lets everybody with an account who has its code join a <see cref="WatchGroup"/>, until it expires or is switched off.
/// </summary>
public class WatchGroupInvitation
{
    /// <summary>
    /// Gets or sets the id. It is no secret and opens nothing.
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
    /// Gets or sets the SHA-256 of the code. The code itself is only known to whoever made or got the invitation.
    /// </summary>
    [MaxLength(64)]
    public required string CodeHash { get; set; }

    /// <summary>
    /// Gets or sets the id of the user who made it.
    /// </summary>
    public Guid CreatedBy { get; set; }

    /// <summary>
    /// Gets or sets the user who made it.
    /// </summary>
    public User? Creator { get; set; }

    /// <summary>
    /// Gets or sets when it was made.
    /// </summary>
    public DateTime DateCreated { get; set; }

    /// <summary>
    /// Gets or sets when it stops working.
    /// </summary>
    public DateTime DateExpires { get; set; }
}
