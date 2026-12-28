using System;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Something one person should hear about.
/// </summary>
public class UserNotification
{
    /// <summary>
    /// The longest <see cref="Topic"/>.
    /// </summary>
    public const int MaxTopicLength = 80;

    /// <summary>
    /// Gets or sets the id. Later ones are higher.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets who should hear about it.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets what the person can switch off to get no more of these.
    /// </summary>
    public NotificationKind Kind { get; set; }

    /// <summary>
    /// Gets or sets what happened.
    /// </summary>
    public NotificationEvent Event { get; set; }

    /// <summary>
    /// Gets or sets what it is about. As long as it is not read, something new about the same takes its place.
    /// </summary>
    public required string Topic { get; set; }

    /// <summary>
    /// Gets or sets who did it, or null.
    /// </summary>
    public Guid? ActorId { get; set; }

    /// <summary>
    /// Gets or sets the rest, as JSON.
    /// </summary>
    public required string Details { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bell shows it. Some people only want it on their phone.
    /// </summary>
    public bool IsInBell { get; set; }

    /// <summary>
    /// Gets or sets when it happened.
    /// </summary>
    public DateTime DateCreated { get; set; }

    /// <summary>
    /// Gets or sets when the person read it, or null.
    /// </summary>
    public DateTime? DateRead { get; set; }
}
