using System.ComponentModel.DataAnnotations;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Api.Models.RequestDtos;

/// <summary>
/// A film or series somebody would like to have.
/// </summary>
public class AskForMediaDto
{
    /// <summary>
    /// Gets or sets whether it is a film or a series.
    /// </summary>
    [Required]
    public MediaRequestKind Kind { get; set; }

    /// <summary>
    /// Gets or sets its number at TMDB or TheTVDB.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int ExternalId { get; set; }

    /// <summary>
    /// Gets or sets how much of a series is wanted.
    /// </summary>
    public MediaRequestSeasons Seasons { get; set; }
}
