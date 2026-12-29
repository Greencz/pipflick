namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// The screens of the guided setup.
/// </summary>
public enum ConnectedAppsSetupStep
{
    /// <summary>
    /// Nobody began.
    /// </summary>
    Start = 0,

    /// <summary>
    /// The address and key of Radarr.
    /// </summary>
    Radarr = 1,

    /// <summary>
    /// Where films go.
    /// </summary>
    RadarrFolder = 2,

    /// <summary>
    /// The quality of films.
    /// </summary>
    RadarrQuality = 3,

    /// <summary>
    /// The address and key of Sonarr.
    /// </summary>
    Sonarr = 4,

    /// <summary>
    /// Where series go.
    /// </summary>
    SonarrFolder = 5,

    /// <summary>
    /// The quality of series.
    /// </summary>
    SonarrQuality = 6,

    /// <summary>
    /// The address and key of Bazarr.
    /// </summary>
    Bazarr = 7,

    /// <summary>
    /// Whether Bazarr sees the same folders.
    /// </summary>
    BazarrFolder = 8,

    /// <summary>
    /// The languages of subtitles.
    /// </summary>
    BazarrLanguage = 9,

    /// <summary>
    /// What works and what does not.
    /// </summary>
    Result = 10,

    /// <summary>
    /// Getting one title to see that it works.
    /// </summary>
    Proof = 11,

    /// <summary>
    /// Everything was seen.
    /// </summary>
    Done = 12,

    /// <summary>
    /// The qualities people can choose, which are the same for films and series.
    /// </summary>
    Quality = 13
}
