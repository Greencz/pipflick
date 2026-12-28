using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Subtitles;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// Remembers how far people moved the subtitles of a film.
/// </summary>
public interface ISubtitleTimings
{
    /// <summary>
    /// Gets what one person set for a film.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="video">The film or episode.</param>
    /// <returns>The tracks that are moved.</returns>
    Task<IReadOnlyList<SubtitleTimingDto>> GetAsync(Guid userId, Video video);

    /// <summary>
    /// Remembers it for one person.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="video">The film or episode.</param>
    /// <param name="timing">The track and how far it is moved. Zero forgets it.</param>
    /// <returns>Whether there is such a track.</returns>
    Task<bool> SetAsync(Guid userId, Video video, SubtitleTimingDto timing);

    /// <summary>
    /// Forgets it for everybody, because the file was replaced by another one.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="path">The subtitle file.</param>
    /// <returns>A task.</returns>
    Task ForgetAsync(Guid itemId, string path);

    /// <summary>
    /// Keeps what everybody sees the same after the server itself moved the subtitles.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="track">What the track is remembered by.</param>
    /// <param name="milliseconds">By how much the server moved them, or null when it was not by the same amount everywhere.</param>
    /// <returns>A task.</returns>
    Task RebaseAsync(Guid itemId, string track, int? milliseconds);
}
