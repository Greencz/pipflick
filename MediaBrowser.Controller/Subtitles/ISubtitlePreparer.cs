using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// Takes the subtitles out of a video file before anyone needs them.
/// Without this the whole file is read when the first subtitle is asked for, while the film is already playing.
/// </summary>
public interface ISubtitlePreparer
{
    /// <summary>
    /// Prepares the subtitles of a video soon, one video at a time. Only the most recent requests are kept.
    /// </summary>
    /// <param name="itemId">The id of the video.</param>
    void Queue(Guid itemId);

    /// <summary>
    /// Prepares the subtitles of a video now. Does nothing for subtitles that are ready.
    /// </summary>
    /// <param name="video">The video.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that ends when the subtitles are ready.</returns>
    Task PrepareAsync(Video video, CancellationToken cancellationToken);
}
