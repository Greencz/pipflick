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
    /// Gets or sets the seasons that are wanted, like "1,3", or null for all of them.
    /// </summary>
    public string? SeasonNumbers { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether new episodes are wanted as they come out.
    /// </summary>
    public bool WantsNewEpisodes { get; set; }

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

    /// <summary>
    /// Gets or sets a value indicating whether friends don't see it.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>
    /// Gets or sets why an administrator said no, or null.
    /// </summary>
    public string? DeclineReason { get; set; }

    /// <summary>
    /// Gets or sets the last problem people were told about.
    /// </summary>
    public MediaRequestProblem Problem { get; set; }

    /// <summary>
    /// Gets or sets how many of the wanted episodes were in the library when people last heard about it.
    /// </summary>
    public int EpisodesTold { get; set; }

    /// <summary>
    /// Gets or sets the quality it is wanted in, or null when nobody chose one.
    /// </summary>
    public MediaQuality? Quality { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it is here already, and a better copy is wanted.
    /// </summary>
    public bool IsReplacement { get; set; }

    /// <summary>
    /// Gets or sets the languages of the subtitles that are wanted with it, separated by commas, or null.
    /// </summary>
    public string? SubtitleLanguages { get; set; }
}
