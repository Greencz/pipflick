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
    /// Gets films or series to look through that are not here.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="kind">Whether films or series are wanted.</param>
    /// <param name="list">Which of them.</param>
    /// <param name="filter">What they have to be like.</param>
    /// <param name="page">Which page, starting with 1.</param>
    /// <param name="language">The language of titles and descriptions, or null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>One page.</returns>
    Task<MediaDiscoverDto> DiscoverAsync(Guid userId, MediaRequestKind kind, MediaDiscoverList list, MediaDiscoverFilter filter, int page, string? language, CancellationToken cancellationToken);

    /// <summary>
    /// Gets what helps to decide whether to watch something.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">The number at TMDB or TheTVDB.</param>
    /// <param name="language">The language of the genres, or null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What is known, or null when that is nothing.</returns>
    Task<MediaAboutDto?> GetAboutAsync(MediaRequestKind kind, int externalId, string? language, CancellationToken cancellationToken);

    /// <summary>
    /// Gets what a film or series is called and what it is about.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">The number at TMDB or TheTVDB.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The film or series, or null when there is none.</returns>
    Task<MediaTitleDto?> FindAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the seasons of a series and which of them are here.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="externalId">The number at TheTVDB.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The seasons, or null when there is no such series.</returns>
    Task<SeriesSeasonsDto?> GetSeasonsAsync(Guid userId, int externalId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets what a user asked for and what friends of theirs wait for, or everything for an administrator.
    /// </summary>
    /// <param name="userId">Who is looking.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The requests.</returns>
    Task<MediaRequestsDto> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a film or series. It is downloaded straight away unless an administrator wants to be asked first.
    /// </summary>
    /// <param name="userId">Who asks.</param>
    /// <param name="ask">What is asked for.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What becomes of it.</returns>
    Task<MediaAskOutcome> AskAsync(Guid userId, MediaAsk ask, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the qualities people can choose, and what they mean for one title.
    /// </summary>
    /// <param name="userId">Who wants to know.</param>
    /// <param name="kind">Whether it is about films or series.</param>
    /// <param name="externalId">The number of a title, or null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The qualities.</returns>
    Task<MediaQualitiesDto> GetQualitiesAsync(Guid userId, MediaRequestKind kind, int? externalId, CancellationToken cancellationToken);

    /// <summary>
    /// Has a title come in another quality, for everybody who waits for it. A film that is here is replaced once the better one came.
    /// </summary>
    /// <param name="userId">Who wants it.</param>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">Its number at TMDB for a film or at TheTVDB for a series.</param>
    /// <param name="quality">The quality.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What becomes of it.</returns>
    Task<MediaAskOutcome> ChangeQualityAsync(Guid userId, MediaRequestKind kind, int externalId, MediaQuality quality, CancellationToken cancellationToken);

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
    /// Shows a request to friends or hides it from them.
    /// </summary>
    /// <param name="userId">Who asked for it.</param>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="isHidden">Whether friends don't get to see it.</param>
    /// <returns>Whether this user has such a request.</returns>
    Task<bool> SetHiddenAsync(Guid userId, Guid requestId, bool isHidden);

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
    /// Changes how requests are treated. Once nobody has to be asked any more, what waits for an answer starts by itself.
    /// </summary>
    /// <param name="options">How requests are treated.</param>
    void SaveSettings(MediaRequestsOptions options);
}
