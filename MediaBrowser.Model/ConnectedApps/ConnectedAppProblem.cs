namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// Why an app that answers cannot do its work yet.
/// </summary>
public enum ConnectedAppProblem
{
    /// <summary>
    /// It has no folder to put films or series into.
    /// </summary>
    NoFolder = 0,

    /// <summary>
    /// It cannot open its own folder.
    /// </summary>
    FolderNotOpen = 1,

    /// <summary>
    /// The folder that was chosen is no longer set up there.
    /// </summary>
    ChosenFolderGone = 2,

    /// <summary>
    /// It has no quality profile.
    /// </summary>
    NoQuality = 3,

    /// <summary>
    /// The quality profile that was chosen is gone.
    /// </summary>
    ChosenQualityGone = 4,

    /// <summary>
    /// No website to search is set up.
    /// </summary>
    NoIndexer = 5,

    /// <summary>
    /// None of the websites to search answers.
    /// </summary>
    IndexersNotAnswering = 6,

    /// <summary>
    /// No program to download with is set up.
    /// </summary>
    NoDownloader = 7,

    /// <summary>
    /// The program to download with does not answer.
    /// </summary>
    DownloaderNotAnswering = 8,

    /// <summary>
    /// The program to download with puts files where the app cannot find them.
    /// </summary>
    DownloadsNotVisible = 9,

    /// <summary>
    /// Bazarr does not know which languages are wanted.
    /// </summary>
    NoLanguages = 10,

    /// <summary>
    /// The language profile that was chosen is gone.
    /// </summary>
    ChosenLanguagesGone = 11,

    /// <summary>
    /// Bazarr has no website to get subtitles from.
    /// </summary>
    NoSubtitleSources = 12,

    /// <summary>
    /// Bazarr is not connected with Radarr, so it knows no films.
    /// </summary>
    BazarrWithoutRadarr = 13,

    /// <summary>
    /// Bazarr is not connected with Sonarr, so it knows no series.
    /// </summary>
    BazarrWithoutSonarr = 14
}
