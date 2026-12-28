using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.NotificationDtos;

/// <summary>
/// What a browser says when it wants to show messages while the app is closed.
/// </summary>
public class RegisterPushDeviceDto
{
    /// <summary>
    /// Gets or sets the address at the push service.
    /// </summary>
    [Required]
    [MaxLength(1000)]
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the public key of the device.
    /// </summary>
    [Required]
    [MaxLength(200)]
    public string PublicKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the secret the messages are locked with.
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Secret { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the time zone the device is in.
    /// </summary>
    [MaxLength(100)]
    public string? TimeZone { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to leave it when somebody removed the device.
    /// </summary>
    public bool OnlyIfKnown { get; set; }
}
