using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// A browser that shows messages while the app is closed.
/// </summary>
public class PushDevice
{
    /// <summary>
    /// The longest <see cref="Endpoint"/>.
    /// </summary>
    public const int MaxEndpointLength = 1000;

    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets whose device it is.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the id the device signs in with. Without a valid sign-in nothing is sent to it.
    /// </summary>
    public required string DeviceId { get; set; }

    /// <summary>
    /// Gets or sets how it is called.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the address at the push service. Whoever knows it can send to the device, so it is never logged or handed out.
    /// </summary>
    public required string Endpoint { get; set; }

    /// <summary>
    /// Gets or sets the public key of the device.
    /// </summary>
    public required string PublicKey { get; set; }

    /// <summary>
    /// Gets or sets the secret the message is locked with.
    /// </summary>
    public required string Secret { get; set; }

    /// <summary>
    /// Gets or sets the public key of this server the device trusts.
    /// </summary>
    public required string ServerKey { get; set; }

    /// <summary>
    /// Gets or sets the time zone the device is in, for the quiet hours.
    /// </summary>
    public string? TimeZone { get; set; }

    /// <summary>
    /// Gets or sets when it was added.
    /// </summary>
    public DateTime DateAdded { get; set; }

    /// <summary>
    /// Gets or sets when the app was last opened on it.
    /// </summary>
    public DateTime DateLastSeen { get; set; }
}
