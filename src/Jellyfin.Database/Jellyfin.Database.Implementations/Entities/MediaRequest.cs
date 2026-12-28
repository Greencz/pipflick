using System;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// A film or series somebody would like to have here.
/// </summary>
public class MediaRequest
{
    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets who asked.
    /// </summary>
    public Guid UserId { get; set; }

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
    /// Gets or sets how much of a series is wanted.
    /// </summary>
    public MediaRequestSeasons Seasons { get; set; }

    /// <summary>
    /// Gets or sets when it was asked for.
    /// </summary>
    public DateTime DateAsked { get; set; }

    /// <summary>
    /// Gets or sets when an administrator said yes, or null.
    /// </summary>
    public DateTime? DateApproved { get; set; }

    /// <summary>
    /// Gets or sets when an administrator said no, or null.
    /// </summary>
    public DateTime? DateDeclined { get; set; }

    /// <summary>
    /// Gets or sets when it turned up in the library, or null.
    /// </summary>
    public DateTime? DateArrived { get; set; }

    /// <summary>
    /// Gets or sets the item it became in the library, or null.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether something happened that the one who asked has not looked at.
    /// </summary>
    public bool IsNews { get; set; }
}
