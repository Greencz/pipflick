using System.Collections.Generic;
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
    /// Gets or sets the seasons that are wanted. Nothing means all of them.
    /// </summary>
    [MaxLength(200)]
    public IReadOnlyList<int>? Seasons { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether new episodes are wanted as they come out.
    /// </summary>
    public bool WantsNewEpisodes { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether friends don't get to see it.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>
    /// Gets or sets the quality, or null for the usual one.
    /// </summary>
    [EnumDataType(typeof(MediaQuality))]
    public MediaQuality? Quality { get; set; }

    /// <summary>
    /// Gets or sets the languages of the subtitles to get with it, like "cs" or "pt-BR".
    /// </summary>
    [MaxLength(8)]
    public IReadOnlyList<string>? SubtitleLanguages { get; set; }
}
