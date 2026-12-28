using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Two people who are friends, or one who asked the other.
/// </summary>
public class Friendship
{
    /// <summary>
    /// Gets or sets who asked.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets who was asked.
    /// </summary>
    public Guid FriendId { get; set; }

    /// <summary>
    /// Gets or sets when it was asked.
    /// </summary>
    public DateTime DateAsked { get; set; }

    /// <summary>
    /// Gets or sets when the other one said yes, or null.
    /// </summary>
    public DateTime? DateAccepted { get; set; }
}
