using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;

namespace MediaBrowser.Controller.Requests;

/// <summary>
/// Lets people ask for films and series, and has Radarr and Sonarr get them.
/// </summary>
public interface IMediaRequests
{
    /// <summary>
    /// Looks for films and series that are not in the library, and for series of which something is missing.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="term">What to look for.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What could be asked for.</returns>
    Task<MediaSearchDto> SearchAsync(Guid userId, string term, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the seasons of a series and which of them are here.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="externalId">The number at TheTVDB.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The seasons, or null when there is no such series.</returns>
    Task<SeriesSeasonsDto?> GetSeasonsAsync(Guid userId, int externalId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets what a user asked for, or everything for an administrator.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The requests.</returns>
    Task<MediaRequestsDto> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a film or series. It is downloaded at once, unless an administrator wants to be asked first.
    /// </summary>
    /// <param name="userId">Who asks.</param>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">The number at TMDB or TheTVDB.</param>
    /// <param name="seasons">The seasons that are wanted, or nothing for all of them.</param>
    /// <param name="wantsNewEpisodes">Whether new episodes are wanted as they come out.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What became of it.</returns>
    Task<MediaAskOutcome> AskAsync(Guid userId, MediaRequestKind kind, int externalId, IReadOnlyList<int>? seasons, bool wantsNewEpisodes, CancellationToken cancellationToken);

    /// <summary>
    /// Says yes, and has it downloaded.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What became of it.</returns>
    Task<MediaAskOutcome> ApproveAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Says no to everybody who asked for the same, and stops it when it was on its way.
    /// </summary>
    /// <param name="administratorId">Who says so.</param>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="reason">Why, or null.</param>
    /// <param name="deleteFiles">Whether the files that came because of it go too.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What became of it.</returns>
    Task<MediaRemoveResult> DeclineAsync(Guid administratorId, Guid requestId, string? reason, bool deleteFiles, CancellationToken cancellationToken);

    /// <summary>
    /// Cancels a request. The download stops when nobody else wants it. What is in the library already stays.
    /// </summary>
    /// <param name="userId">Who wants that. Only the one who asked and administrators may.</param>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="deleteFiles">Whether an administrator also wants the files gone that came because of this request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What became of it.</returns>
    Task<MediaRemoveResult> RemoveAsync(Guid userId, Guid requestId, bool deleteFiles, CancellationToken cancellationToken);

    /// <summary>
    /// Tries again after something went wrong.
    /// </summary>
    /// <param name="userId">Who wants that. Only the one who asked and administrators may.</param>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What became of it.</returns>
    Task<MediaAskOutcome> RetryAsync(Guid userId, Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Remembers that a user looked at what became of their requests.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>A task.</returns>
    Task MarkSeenAsync(Guid userId);

    /// <summary>
    /// Gets how requests are treated, and how much room there is.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings.</returns>
    Task<MediaRequestsSettingsDto> GetSettingsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Changes how requests are treated. Requests that wait for an answer still wait for it afterwards.
    /// </summary>
    /// <param name="options">How requests are treated.</param>
    void SaveSettings(MediaRequestsOptions options);
}
