using System.ComponentModel.DataAnnotations;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Api.Models.RequestDtos;

/// <summary>
/// Another quality for a film or series.
/// </summary>
public class ChangeQualityDto
{
    /// <summary>
    /// Gets or sets a value indicating whether it is a film or a series.
    /// </summary>
    [Required]
    public MediaRequestKind Kind { get; set; }

    /// <summary>
    /// Gets or sets its number at TMDB for a film or at TheTVDB for a series.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int ExternalId { get; set; }

    /// <summary>
    /// Gets or sets the quality.
    /// </summary>
    [Required]
    [EnumDataType(typeof(MediaQuality))]
    public MediaQuality Quality { get; set; }
}
