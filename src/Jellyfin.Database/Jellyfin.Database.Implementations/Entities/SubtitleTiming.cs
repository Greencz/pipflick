using System;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// How far somebody moved the subtitles of a film, so it stays that way.
/// </summary>
public class SubtitleTiming
{
    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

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
    /// Gets or sets by how much, positive shows them later.
    /// </summary>
    public int Milliseconds { get; set; }
}
