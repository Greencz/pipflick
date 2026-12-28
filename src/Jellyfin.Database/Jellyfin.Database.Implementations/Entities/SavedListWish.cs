using System;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// A film or series on a list that is not in the library yet.
/// </summary>
public class SavedListWish
{
    /// <summary>
    /// Gets or sets the list it is on.
    /// </summary>
    public Guid ListId { get; set; }

    /// <summary>
    /// Gets or sets whether it is a film or a series.
    /// </summary>
    public MediaRequestKind Kind { get; set; }

    /// <summary>
    /// Gets or sets its number at TMDB for a film or at TheTVDB for a series.
    /// </summary>
    public int ExternalId { get; set; }

    /// <summary>
    /// Gets or sets the title.
    /// </summary>
    public required string Title { get; set; }

    /// <summary>
    /// Gets or sets the year it came out.
    /// </summary>
    public int? Year { get; set; }

    /// <summary>
    /// Gets or sets the address of the poster.
    /// </summary>
    public string? PosterUrl { get; set; }

    /// <summary>
    /// Gets or sets who put it there.
    /// </summary>
    public Guid AddedBy { get; set; }

    /// <summary>
    /// Gets or sets when it was put there.
    /// </summary>
    public DateTime DateAdded { get; set; }
}
