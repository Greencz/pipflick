using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Subtitles;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// Finds and downloads subtitles through Bazarr.
/// </summary>
public interface ISubtitleFinder
{
    /// <summary>
    /// Searches for subtitles, or picks up a search that is already running.
    /// </summary>
    /// <param name="video">The film or episode.</param>
    /// <param name="isFresh">Whether to search again when there is a recent result.</param>
    /// <param name="maxWait">How long to wait before answering that it is still searching.</param>
    /// <param name="cancellationToken">The cancellation token. It ends the waiting, not the search.</param>
    /// <returns>The results.</returns>
    Task<SubtitleSearchDto> SearchAsync(Video video, bool isFresh, TimeSpan maxWait, CancellationToken cancellationToken);

    /// <summary>
    /// Downloads one of the results next to the film.
    /// </summary>
    /// <param name="video">The film or episode.</param>
    /// <param name="id">The id of the result.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How it ended and the new track.</returns>
    Task<SubtitleDownloadDto> DownloadAsync(Video video, string id, CancellationToken cancellationToken);
}
