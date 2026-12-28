using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;

namespace MediaBrowser.Model.Social;

/// <summary>
/// Tells a client to ask for something again.
/// </summary>
/// <param name="Part">What changed.</param>
/// <param name="AskedBy">The name of somebody who just asked for something, or null.</param>
/// <param name="Title">The film or series this is about, or null.</param>
/// <param name="News">What happened to the film or series somebody asked for.</param>
/// <param name="Reason">Why an administrator said no, or null.</param>
/// <param name="Problem">Why it does not get any further.</param>
/// <param name="EpisodesHere">How many of the wanted episodes are here, or null.</param>
/// <param name="EpisodesWanted">How many episodes are wanted, or null.</param>
public record SocialUpdate(
    SocialPart Part,
    string? AskedBy = null,
    string? Title = null,
    MediaRequestNews News = MediaRequestNews.None,
    string? Reason = null,
    MediaRequestProblem Problem = MediaRequestProblem.None,
    int? EpisodesHere = null,
    int? EpisodesWanted = null);
