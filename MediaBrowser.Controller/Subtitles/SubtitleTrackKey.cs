using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// What a subtitle track is remembered by.
/// </summary>
public static class SubtitleTrackKey
{
    /// <summary>
    /// The index changes when files are added next to the film. The name of a file and the order inside the film do not.
    /// </summary>
    /// <param name="stream">The subtitle track.</param>
    /// <param name="tracks">All tracks of the film.</param>
    /// <returns>What it is remembered by.</returns>
    public static string Get(MediaStream stream, IReadOnlyList<MediaStream> tracks)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var key = stream.IsExternal && !string.IsNullOrEmpty(stream.Path)
            ? Path.GetFileName(stream.Path)
            : FormattableString.Invariant($"#{tracks.Count(i => i.Type == MediaStreamType.Subtitle && !i.IsExternal && i.Index < stream.Index)} {stream.Codec} {stream.Language}");
        return key.Length > 400 ? key[^400..] : key;
    }
}
