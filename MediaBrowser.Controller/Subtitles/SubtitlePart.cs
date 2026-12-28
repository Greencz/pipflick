namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// A stretch of subtitles that is moved by the same amount.
/// </summary>
/// <param name="From">The first moment it is used for, in milliseconds of the subtitle file.</param>
/// <param name="Move">By how many milliseconds, positive is later.</param>
public record SubtitlePart(int From, int Move);
