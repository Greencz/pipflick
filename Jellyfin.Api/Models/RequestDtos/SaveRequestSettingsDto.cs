using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.RequestDtos;

/// <summary>
/// How requests are treated.
/// </summary>
public class SaveRequestSettingsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether an administrator has to say yes first.
    /// </summary>
    [Required]
    public bool NeedsApproval { get; set; }

    /// <summary>
    /// Gets or sets how many gigabytes have to stay free. Zero turns it off.
    /// </summary>
    [Range(0, 100_000)]
    public int KeepFreeGigabytes { get; set; }
}
