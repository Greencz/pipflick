using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Subtitles;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// Finds out whether subtitles match what is said in a film.
/// </summary>
public interface ISubtitleFitChecker
{
    /// <summary>
    /// Gets what is known so far.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <returns>The tracks that can be checked.</returns>
    IReadOnlyList<SubtitleFitDto> GetFits(Guid itemId);

    /// <summary>
    /// Checks the tracks that are new or changed. Listening to a film takes a minute or so, but only the first time.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    Task CheckAsync(MediaSourceInfo source, CancellationToken cancellationToken);
}
