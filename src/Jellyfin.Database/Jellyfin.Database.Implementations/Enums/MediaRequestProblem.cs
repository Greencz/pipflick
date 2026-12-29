namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// Why something somebody asked for does not get any further.
/// </summary>
public enum MediaRequestProblem
{
    /// <summary>
    /// Nothing is wrong.
    /// </summary>
    None = 0,

    /// <summary>
    /// It was looked for and nothing turned up yet.
    /// </summary>
    NothingFound = 1,

    /// <summary>
    /// The disk is nearly full.
    /// </summary>
    NoSpace = 2,

    /// <summary>
    /// The download broke.
    /// </summary>
    DownloadFailed = 3,

    /// <summary>
    /// It was downloaded, but could not be put into the library.
    /// </summary>
    ImportFailed = 4,

    /// <summary>
    /// The download does not move.
    /// </summary>
    Stalled = 5,

    /// <summary>
    /// Somebody paused the download.
    /// </summary>
    Paused = 6,

    /// <summary>
    /// The program that downloads does not answer Radarr or Sonarr.
    /// </summary>
    DownloaderNotAnswering = 7,

    /// <summary>
    /// Radarr or Sonarr does not answer.
    /// </summary>
    NotAnswering = 8,

    /// <summary>
    /// Somebody took it out of Radarr or Sonarr.
    /// </summary>
    Removed = 9,

    /// <summary>
    /// It was downloaded, but the library does not see it. The folders do not match.
    /// </summary>
    NotInLibrary = 10,

    /// <summary>
    /// Hardly anybody shares it, so it would take very long.
    /// </summary>
    Slow = 11
}
