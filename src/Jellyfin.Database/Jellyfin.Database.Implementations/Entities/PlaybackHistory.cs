using System;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// One time somebody watched something. Kept when the file is deleted later.
/// </summary>
public class PlaybackHistory
{
    /// <summary>
    /// Gets or sets the id of the entry.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the id of the item.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the id of the series, for an episode.
    /// </summary>
    public Guid? SeriesId { get; set; }

    /// <summary>
    /// Gets or sets the title of the film, or of the series for an episode.
    /// </summary>
    [MaxLength(500)]
    public required string Title { get; set; }

    /// <summary>
    /// Gets or sets the id of the group the user was watching with.
    /// </summary>
    public Guid? GroupId { get; set; }

    /// <summary>
    /// Gets or sets when it started.
    /// </summary>
    public DateTime DateStarted { get; set; }

    /// <summary>
    /// Gets or sets how long it was playing, pauses not included.
    /// </summary>
    public long PlayedTicks { get; set; }
}
