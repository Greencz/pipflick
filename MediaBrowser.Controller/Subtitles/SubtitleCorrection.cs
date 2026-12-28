using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// What has to be done to subtitles so they match the film.
/// </summary>
/// <param name="Speed">What times are multiplied by, for films that run faster on television.</param>
/// <param name="Parts">How far they are moved afterwards, ordered by time. More than one when a scene is missing.</param>
public record SubtitleCorrection(double Speed, IReadOnlyList<SubtitlePart> Parts)
{
    /// <summary>
    /// Gets when a line is shown. A line is never torn apart, so both ends move like its beginning.
    /// </summary>
    /// <param name="start">When it begins in the file.</param>
    /// <param name="end">When it ends in the file.</param>
    /// <returns>When it begins and ends in the film.</returns>
    public (TimeSpan Start, TimeSpan End) Apply(TimeSpan start, TimeSpan end)
    {
        var move = 0;
        for (var i = 0; i < Parts.Count && (i == 0 || Parts[i].From <= start.TotalMilliseconds); i++)
        {
            move = Parts[i].Move;
        }

        return (Move(start, move), Move(end, move));
    }

    private TimeSpan Move(TimeSpan time, int milliseconds)
    {
        var moved = Math.Round((time.TotalMilliseconds * Speed) + milliseconds);
        return moved <= 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(moved);
    }
}
