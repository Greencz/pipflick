using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// Remembers which subtitles match their film.
/// </summary>
public interface ISubtitleFits
{
    /// <summary>
    /// Gets what is known about a track.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="stream">The subtitle track.</param>
    /// <param name="tracks">All tracks of the film.</param>
    /// <returns>What is known, or null.</returns>
    SubtitleFit? Get(Guid itemId, MediaStream stream, IReadOnlyList<MediaStream> tracks);

    /// <summary>
    /// Gets what a track looked like when it was checked.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="key">What the track is remembered by.</param>
    /// <returns>The fingerprint, or null when it was never checked.</returns>
    string? GetFingerprint(Guid itemId, string key);

    /// <summary>
    /// Leaves out the tracks nobody should get without asking for them.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="tracks">All tracks of the film.</param>
    /// <param name="isOnlyBest">Whether to leave out those as well for which there is a better one in the same language.</param>
    /// <returns>The tracks to choose from.</returns>
    IReadOnlyList<MediaStream> GetGood(Guid itemId, IReadOnlyList<MediaStream> tracks, bool isOnlyBest);

    /// <summary>
    /// Remembers it.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="key">What the track is remembered by.</param>
    /// <param name="fingerprint">What the track looks like now.</param>
    /// <param name="fit">What was found out.</param>
    /// <returns>A task.</returns>
    Task SetAsync(Guid itemId, string key, string fingerprint, SubtitleFit fit);
}
