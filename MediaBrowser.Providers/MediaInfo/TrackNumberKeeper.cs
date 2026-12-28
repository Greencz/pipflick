using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.Providers.MediaInfo;

/// <summary>
/// Keeps remembered sound and subtitle choices on the same track when a file gets renumbered,
/// which happens every time a subtitle file is added next to it.
/// </summary>
public class TrackNumberKeeper
{
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly IPathManager _pathManager;
    private readonly ILogger<TrackNumberKeeper> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrackNumberKeeper"/> class.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="pathManager">The path manager.</param>
    /// <param name="logger">The logger.</param>
    public TrackNumberKeeper(IUserManager userManager, IUserDataManager userDataManager, IPathManager pathManager, ILogger<TrackNumberKeeper> logger)
    {
        _userManager = userManager;
        _userDataManager = userDataManager;
        _pathManager = pathManager;
        _logger = logger;
    }

    /// <summary>
    /// Finds the new number of a track.
    /// </summary>
    /// <param name="index">The old number, or -1 for subtitles off.</param>
    /// <param name="type">The type of the track.</param>
    /// <param name="oldStreams">The tracks before the change.</param>
    /// <param name="newStreams">The tracks after the change.</param>
    /// <returns>The new number, or null when the track is gone.</returns>
    public static int? FindNewIndex(int? index, MediaStreamType type, IReadOnlyList<MediaStream> oldStreams, IReadOnlyList<MediaStream> newStreams)
    {
        if (index is null or < 0)
        {
            return index;
        }

        var old = oldStreams.FirstOrDefault(i => i.Index == index && i.Type == type);
        if (old is null)
        {
            return null;
        }

        // Identical tracks keep their order
        var position = oldStreams.Where(i => IsSameTrack(i, old)).TakeWhile(i => i.Index != old.Index).Count();
        var matches = newStreams.Where(i => IsSameTrack(i, old)).ToList();
        return matches.Count == 0 ? null : matches[Math.Min(position, matches.Count - 1)].Index;
    }

    /// <summary>
    /// Adds the subtitle files after the tracks of the film, those that were there before first.
    /// Somebody may be watching right now, and their player keeps asking for tracks by the old numbers.
    /// </summary>
    /// <param name="streams">The tracks of the film.</param>
    /// <param name="files">The subtitle files next to it.</param>
    /// <param name="oldStreams">The tracks before the change.</param>
    public static void AddFiles(ICollection<MediaStream> streams, IReadOnlyList<MediaStream> files, IReadOnlyList<MediaStream> oldStreams)
    {
        foreach (var file in files.OrderBy(file => oldStreams.FirstOrDefault(i => IsSameTrack(i, file))?.Index ?? int.MaxValue))
        {
            streams.Add(file);
        }
    }

    /// <summary>
    /// Moves every user's remembered tracks to their new numbers.
    /// </summary>
    /// <param name="video">The video.</param>
    /// <param name="oldStreams">The tracks before the change.</param>
    /// <param name="newStreams">The tracks after the change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public void Update(Video video, IReadOnlyList<MediaStream> oldStreams, IReadOnlyList<MediaStream> newStreams, CancellationToken cancellationToken)
    {
        if (oldStreams.Count == 0
            || (oldStreams.Count == newStreams.Count && oldStreams.Zip(newStreams).All(i => i.First.Index == i.Second.Index && IsSameTrack(i.First, i.Second))))
        {
            return;
        }

        DeleteExtractedSubtitles(video, oldStreams, newStreams);

        foreach (var user in _userManager.GetUsers())
        {
            var data = _userDataManager.GetUserData(user, video);
            if (data is null || (data.AudioStreamIndex is null && data.SubtitleStreamIndex is null))
            {
                continue;
            }

            var audio = FindNewIndex(data.AudioStreamIndex, MediaStreamType.Audio, oldStreams, newStreams);
            var subtitle = FindNewIndex(data.SubtitleStreamIndex, MediaStreamType.Subtitle, oldStreams, newStreams);
            if (audio == data.AudioStreamIndex && subtitle == data.SubtitleStreamIndex)
            {
                continue;
            }

            data.AudioStreamIndex = audio;
            data.SubtitleStreamIndex = subtitle;
            _userDataManager.SaveUserData(user, video, data, UserDataSaveReason.UpdateUserData, cancellationToken);
        }
    }

    private static bool IsSameTrack(MediaStream a, MediaStream b)
        => a.Type == b.Type
            && a.IsExternal == b.IsExternal
            && a.IsForced == b.IsForced
            && a.IsHearingImpaired == b.IsHearingImpaired
            && string.Equals(a.Language, b.Language, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
            && string.Equals(a.Codec, b.Codec, StringComparison.OrdinalIgnoreCase)
            && (!a.IsExternal || string.Equals(a.Path, b.Path, StringComparison.Ordinal));

    /// <summary>
    /// Subtitles taken out of the film are kept under their number, so under a new number they would be the wrong ones.
    /// </summary>
    private void DeleteExtractedSubtitles(Video video, IReadOnlyList<MediaStream> oldStreams, IReadOnlyList<MediaStream> newStreams)
    {
        static IEnumerable<MediaStream> Inside(IReadOnlyList<MediaStream> streams) => streams.Where(i => i.Type == MediaStreamType.Subtitle && !i.IsExternal);
        if (Inside(oldStreams).Select(i => i.Index).SequenceEqual(Inside(newStreams).Select(i => i.Index)))
        {
            return;
        }

        var folder = _pathManager.GetSubtitleFolderPath(video.Id.ToString("N", CultureInfo.InvariantCulture));
        if (folder is null || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not delete the old subtitles in {Folder}", folder);
        }
    }
}
