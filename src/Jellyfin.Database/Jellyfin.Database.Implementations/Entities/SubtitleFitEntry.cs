using System;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Whether a subtitle track matches its film.
/// </summary>
public class SubtitleFitEntry
{
    /// <summary>
    /// Gets or sets the id of the film or episode.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets which subtitles: the name of the file, or the place inside the film.
    /// </summary>
    [MaxLength(400)]
    public required string Track { get; set; }

    /// <summary>
    /// Gets or sets what the files looked like when it was checked.
    /// </summary>
    [MaxLength(200)]
    public required string Fingerprint { get; set; }

    /// <summary>
    /// Gets or sets the outcome.
    /// </summary>
    public int State { get; set; }

    /// <summary>
    /// Gets or sets what is done to the subtitles before they are shown, as JSON.
    /// </summary>
    public string? Correction { get; set; }
}
