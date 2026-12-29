using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Subtitles;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// Finds and downloads subtitles through Bazarr.
/// </summary>
public interface ISubtitleFinder
{
    /// <summary>
    /// Gets every language subtitles can be searched in.
    /// </summary>
    /// <param name="readerLanguage">The language to name them in, or nothing for English.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The languages, or why there are none.</returns>
    Task<SubtitleLanguagesDto> GetLanguagesAsync(string? readerLanguage, CancellationToken cancellationToken);

    /// <summary>
    /// Gets which subtitles come by themselves with everything new.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The languages and where they come from.</returns>
    /// <exception cref="ConnectedApps.ConnectedAppException">Bazarr does not answer.</exception>
    Task<SubtitleSetupDto> GetSetupAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Sets Bazarr up for these languages: the profile for everything new, and websites that need no account when there are none yet.
    /// What films and series have already stays.
    /// </summary>
    /// <param name="languages">Language tags or ISO 639 codes. Those Bazarr does not know are left out.</param>
    /// <param name="isMachineTranslated">Whether subtitles translated by a machine are found too.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether Bazarr knows any of the languages.</returns>
    /// <exception cref="ConnectedApps.ConnectedAppException">Bazarr does not answer.</exception>
    Task<bool> SaveSetupAsync(IReadOnlyCollection<string> languages, bool isMachineTranslated, CancellationToken cancellationToken);

    /// <summary>
    /// Makes sure Bazarr looks for subtitles of a film or series in these languages from now on, and starts looking for the missing ones.
    /// The languages it already looks for stay. Never throws because of Bazarr, Radarr or Sonarr.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">The number on TMDB for a film, on TheTVDB for a series.</param>
    /// <param name="languages">Language tags or ISO 639 codes with two or three letters. Those Bazarr does not know are left out.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether Bazarr is looking. False when it does not know the title yet or does not answer, then try again later.</returns>
    Task<bool> AddLanguagesAsync(MediaRequestKind kind, int externalId, IReadOnlyCollection<string> languages, CancellationToken cancellationToken);

    /// <summary>
    /// Searches for subtitles, or picks up a search that is already running.
    /// </summary>
    /// <param name="video">The film or episode.</param>
    /// <param name="language">The only language to look for, as a tag or ISO 639 code, or null for those Bazarr looks for anyway.
    /// Bazarr keeps looking for a new one by itself afterwards.</param>
    /// <param name="isFresh">Whether to search again when there is a recent result.</param>
    /// <param name="maxWait">How long to wait before answering that it is still searching.</param>
    /// <param name="cancellationToken">The cancellation token. It ends the waiting, not the search.</param>
    /// <returns>The results.</returns>
    Task<SubtitleSearchDto> SearchAsync(Video video, string? language, bool isFresh, TimeSpan maxWait, CancellationToken cancellationToken);

    /// <summary>
    /// Downloads one of the results next to the film.
    /// </summary>
    /// <param name="video">The film or episode.</param>
    /// <param name="id">The id of the result.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How it ended and the new track.</returns>
    Task<SubtitleDownloadDto> DownloadAsync(Video video, string id, CancellationToken cancellationToken);
}
