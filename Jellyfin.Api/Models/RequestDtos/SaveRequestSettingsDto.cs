using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Jellyfin.Database.Implementations.Enums;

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

    /// <summary>
    /// Gets or sets the qualities people can choose.
    /// </summary>
    [MaxLength(4)]
    public IReadOnlyList<MediaQuality>? Qualities { get; set; }

    /// <summary>
    /// Gets or sets the quality that is chosen unless somebody changes it.
    /// </summary>
    public MediaQuality? UsualQuality { get; set; }
}
