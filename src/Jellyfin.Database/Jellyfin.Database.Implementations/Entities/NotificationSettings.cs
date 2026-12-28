using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// What one person wants to hear about. Whoever never changed anything has none.
/// </summary>
public class NotificationSettings
{
    /// <summary>
    /// Gets or sets whose settings these are.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the choices, as JSON.
    /// </summary>
    public required string Choices { get; set; }
}
