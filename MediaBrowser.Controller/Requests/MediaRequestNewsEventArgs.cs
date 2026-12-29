using System;
using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;

namespace MediaBrowser.Controller.Requests;

/// <summary>
/// Something happened to a film or series somebody asked for.
/// This is the one place all news about requests come through. Whoever wants to pass them on,
/// adds an <see cref="Events.IEventConsumer{T}"/> for it.
/// </summary>
public class MediaRequestNewsEventArgs : EventArgs
{
    /// <summary>
    /// Gets what happened.
    /// </summary>
    public required MediaRequestNews News { get; init; }

    /// <summary>
    /// Gets who should hear about it.
    /// </summary>
    public required IReadOnlyList<Guid> UserIds { get; init; }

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
    /// Gets the address of the poster.
    /// </summary>
    public string? PosterUrl { get; init; }

    /// <summary>
    /// Gets the item in the library, once there is one.
    /// </summary>
    public Guid? ItemId { get; init; }

    /// <summary>
    /// Gets the name of who asked, in news for administrators.
    /// </summary>
    public string? AskedBy { get; init; }

    /// <summary>
    /// Gets why an administrator said no.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Gets why it does not get any further.
    /// </summary>
    public MediaRequestProblem Problem { get; init; }

    /// <summary>
    /// Gets how many of the wanted episodes are here.
    /// </summary>
    public int? EpisodesHere { get; init; }

    /// <summary>
    /// Gets how many episodes are wanted.
    /// </summary>
    public int? EpisodesWanted { get; init; }

    /// <summary>
    /// Gets the quality somebody chose, when that is the news.
    /// </summary>
    public MediaQuality? Quality { get; init; }
}
