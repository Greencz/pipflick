using System;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Notifications;

/// <summary>
/// What a notification is about. Which parts are used depends on what happened.
/// </summary>
public record NotificationDetails
{
    /// <summary>
    /// Gets the film or series.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the name of who asked for it.
    /// </summary>
    public string? AskedBy { get; init; }

    /// <summary>
    /// Gets the name of the group or list, if somebody gave it one.
    /// </summary>
    public string? Place { get; init; }

    /// <summary>
    /// Gets what it opens: something in the library, a group or a list.
    /// </summary>
    public Guid? TargetId { get; init; }

    /// <summary>
    /// Gets what it opens once it stands for more than one, like the series of an episode.
    /// </summary>
    public Guid? ParentId { get; init; }

    /// <summary>
    /// Gets whose picture belongs to it, when what it opens has none.
    /// </summary>
    public Guid? PictureId { get; init; }

    /// <summary>
    /// Gets how many things it stands for.
    /// </summary>
    public int Count { get; init; } = 1;

    /// <summary>
    /// Gets the season of a new episode.
    /// </summary>
    public int? Season { get; init; }

    /// <summary>
    /// Gets the number of a new episode.
    /// </summary>
    public int? Episode { get; init; }

    /// <summary>
    /// Gets how many of the wanted episodes are here.
    /// </summary>
    public int? EpisodesHere { get; init; }

    /// <summary>
    /// Gets how many episodes are wanted.
    /// </summary>
    public int? EpisodesWanted { get; init; }

    /// <summary>
    /// Gets why an administrator said no.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Gets why a request does not get any further.
    /// </summary>
    public MediaRequestProblem? Problem { get; init; }

    /// <summary>
    /// Gets the quality a request comes in now.
    /// </summary>
    public MediaQuality? Quality { get; init; }

    /// <summary>
    /// Gets when a group meets, in UTC.
    /// </summary>
    public DateTime? StartsAt { get; init; }

    /// <summary>
    /// Gets the last chat message.
    /// </summary>
    public string? Text { get; init; }
}
