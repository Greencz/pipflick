namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// How a search for subtitles is going.
/// </summary>
public enum SubtitleSearchState
{
    /// <summary>
    /// It is done.
    /// </summary>
    Done = 0,

    /// <summary>
    /// It is still running, ask again.
    /// </summary>
    Searching = 1,

    /// <summary>
    /// Bazarr is not connected.
    /// </summary>
    NotConnected = 2,

    /// <summary>
    /// Bazarr does not know this film or episode.
    /// </summary>
    NotKnown = 3,

    /// <summary>
    /// No languages are chosen in Bazarr.
    /// </summary>
    NoLanguages = 4,

    /// <summary>
    /// Bazarr did not answer or refused.
    /// </summary>
    Failed = 5,

    /// <summary>
    /// Bazarr does not know the wanted language.
    /// </summary>
    UnknownLanguage = 6
}
