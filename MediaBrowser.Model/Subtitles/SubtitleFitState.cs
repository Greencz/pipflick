namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// Whether subtitles match what is said in the film.
/// </summary>
public enum SubtitleFitState
{
    /// <summary>
    /// Nobody has looked yet.
    /// </summary>
    Checking = 0,

    /// <summary>
    /// They match as they are.
    /// </summary>
    Fits = 1,

    /// <summary>
    /// They match after the server moved them, which it does by itself.
    /// </summary>
    Corrected = 2,

    /// <summary>
    /// They belong to another film or another cut of it.
    /// </summary>
    DoesNotFit = 3,

    /// <summary>
    /// There is too little speech or too few lines to tell.
    /// </summary>
    NotSure = 4
}
