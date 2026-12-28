using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;

namespace MediaBrowser.Controller.Requests;

/// <summary>
/// Lets people ask for films and series, and has Radarr and Sonarr get them once an administrator says yes.
/// </summary>
public interface IMediaRequests
{
    /// <summary>
    /// Looks for films and series that are not in the library.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="term">What to look for.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What could be asked for.</returns>
    Task<MediaSearchDto> SearchAsync(Guid userId, string term, CancellationToken cancellationToken);

    /// <summary>
    /// Gets what a user asked for, or everything for an administrator.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The requests.</returns>
    Task<MediaRequestsDto> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a film or series. When an administrator does, it is approved at once.
    /// </summary>
    /// <param name="userId">Who asks.</param>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">The number at TMDB or TheTVDB.</param>
    /// <param name="seasons">How much of a series is wanted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether there is such a film or series.</returns>
    Task<bool> AskAsync(Guid userId, MediaRequestKind kind, int externalId, MediaRequestSeasons seasons, CancellationToken cancellationToken);

    /// <summary>
    /// Says yes, and has it downloaded.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether there is such a request.</returns>
    Task<bool> ApproveAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Says no.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <returns>Whether there is such a request that still waits.</returns>
    Task<bool> DeclineAsync(Guid requestId);

    /// <summary>
    /// Forgets a request. What is already being downloaded still comes.
    /// </summary>
    /// <param name="userId">Who wants that. Only the one who asked and administrators may.</param>
    /// <param name="requestId">The id of the request.</param>
    /// <returns>Whether there was such a request.</returns>
    Task<bool> RemoveAsync(Guid userId, Guid requestId);

    /// <summary>
    /// Remembers that a user looked at what became of their requests.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>A task.</returns>
    Task MarkSeenAsync(Guid userId);
}
