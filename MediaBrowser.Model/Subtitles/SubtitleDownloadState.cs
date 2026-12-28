namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// How a download of subtitles ended.
/// </summary>
public enum SubtitleDownloadState
{
    /// <summary>
    /// They are there and can be turned on.
    /// </summary>
    Done = 0,

    /// <summary>
    /// The result is too old, search again.
    /// </summary>
    Expired = 1,

    /// <summary>
    /// The website or Bazarr failed.
    /// </summary>
    Failed = 2,

    /// <summary>
    /// Bazarr saved them, but not in a folder this server sees.
    /// </summary>
    NotVisible = 3
}
