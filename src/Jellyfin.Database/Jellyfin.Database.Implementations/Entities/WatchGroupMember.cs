using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Somebody in a <see cref="WatchGroup"/>.
/// </summary>
public class WatchGroupMember
{
    /// <summary>
    /// Gets or sets the id of the group.
    /// </summary>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the group.
    /// </summary>
    public WatchGroup? Group { get; set; }

    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the user.
    /// </summary>
    public User? User { get; set; }

    /// <summary>
    /// Gets or sets the number of the colour this person has in the group.
    /// </summary>
    public int Color { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the person said yes to the invitation.
    /// </summary>
    public bool IsJoined { get; set; }

    /// <summary>
    /// Gets or sets who invited this person.
    /// </summary>
    public Guid? InvitedBy { get; set; }

    /// <summary>
    /// Gets or sets when the person was added.
    /// </summary>
    public DateTime DateAdded { get; set; }
}
