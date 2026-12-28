using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Providers.MediaInfo;

/// <summary>
/// Keeps remembered sound and subtitle choices on the same track when a file gets renumbered,
/// which happens every time a subtitle file is added next to it.
/// </summary>
public class TrackNumberKeeper
{
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrackNumberKeeper"/> class.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    public TrackNumberKeeper(IUserManager userManager, IUserDataManager userDataManager)
    {
        _userManager = userManager;
        _userDataManager = userDataManager;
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
}
