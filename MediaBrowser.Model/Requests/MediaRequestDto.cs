using System;
using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// A film or series somebody asked for.
/// </summary>
public class MediaRequestDto
{
    /// <summary>
    /// Gets the id of the request.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets who asked.
    /// </summary>
    public required Guid UserId { get; init; }

    /// <summary>
    /// Gets the name of who asked.
    /// </summary>
    public required string UserName { get; init; }

    /// <summary>
    /// Gets whether it is a film or a series.
    /// </summary>
    public required MediaRequestKind Kind { get; init; }

    /// <summary>
    /// Gets the number at TMDB or TheTVDB.
    /// </summary>
    public required int ExternalId { get; init; }

    /// <summary>
    /// Gets the title.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets the year it came out.
    /// </summary>
    public int? Year { get; init; }

    /// <summary>
    /// Gets the address of the poster.
    /// </summary>
    public string? PosterUrl { get; init; }

    /// <summary>
    /// Gets the seasons that are wanted, or an empty list for all of them.
    /// </summary>
    public IReadOnlyList<int> Seasons { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether new episodes are wanted as they come out.
    /// </summary>
    public bool WantsNewEpisodes { get; init; }

    /// <summary>
    /// Gets how far it is.
    /// </summary>
    public required MediaRequestState State { get; init; }

    /// <summary>
    /// Gets what is happening while it is on its way.
    /// </summary>
    public MediaRequestStep Step { get; init; }

    /// <summary>
    /// Gets how much of it is downloaded, from 0 to 100, or null.
    /// </summary>
    public int? Progress { get; init; }

    /// <summary>
    /// Gets how many minutes the download still takes, or null.
    /// </summary>
    public int? MinutesLeft { get; init; }

    /// <summary>
    /// Gets how big it is, in bytes, once something was found.
    /// </summary>
    public long? Size { get; init; }

    /// <summary>
    /// Gets how much of it is still missing, in bytes.
    /// </summary>
    public long? SizeLeft { get; init; }

    /// <summary>
    /// Gets the quality it comes in, or null when nobody chose one.
    /// </summary>
    public MediaQuality? Quality { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is here already and a better copy is coming.
    /// </summary>
    public bool IsReplacement { get; init; }

    /// <summary>
    /// Gets when another copy is tried, for a download that does not get on.
    /// </summary>
    public DateTime? DateNextTry { get; init; }

    /// <summary>
    /// Gets another quality it could be had in right now, when there is nothing in the chosen one.
    /// </summary>
    public MediaQuality? OtherQuality { get; init; }

    /// <summary>
    /// Gets how big it is in the other quality, in bytes.
    /// </summary>
    public long? OtherSize { get; init; }

    /// <summary>
    /// Gets the languages of the subtitles that come with it.
    /// </summary>
    public IReadOnlyList<string> SubtitleLanguages { get; init; } = [];

    /// <summary>
    /// Gets why it does not get any further.
    /// </summary>
    public MediaRequestProblem Problem { get; init; }

    /// <summary>
    /// Gets what the app itself says about the problem. Only for administrators.
    /// </summary>
    public string? ProblemDetail { get; init; }

    /// <summary>
    /// Gets when it, or the next part of it, comes out.
    /// </summary>
    public DateTime? DateOut { get; init; }

    /// <summary>
    /// Gets how many of the wanted episodes are in the library.
    /// </summary>
    public int? EpisodesHere { get; init; }

    /// <summary>
    /// Gets how many episodes are wanted.
    /// </summary>
    public int? EpisodesWanted { get; init; }

    /// <summary>
    /// Gets why an administrator said no.
    /// </summary>
    public string? DeclineReason { get; init; }

    /// <summary>
    /// Gets the item in the library.
    /// </summary>
    public Guid? ItemId { get; init; }

    /// <summary>
    /// Gets a value indicating whether something happened that the one who asked has not looked at.
    /// </summary>
    public bool IsNews { get; init; }

    /// <summary>
    /// Gets a value indicating whether friends don't see it.
    /// </summary>
    public bool IsHidden { get; init; }

    /// <summary>
    /// Gets when it was asked for.
    /// </summary>
    public DateTime DateAsked { get; init; }

    /// <summary>
    /// Gets a value indicating whether cancelling could also delete what already came. Only for administrators.
    /// </summary>
    public bool CanDeleteFiles { get; init; }
}
