namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// The apps this server can use.
/// </summary>
public enum ConnectedAppKind
{
    /// <summary>
    /// Gets films.
    /// </summary>
    Radarr = 0,

    /// <summary>
    /// Gets series.
    /// </summary>
    Sonarr = 1,

    /// <summary>
    /// Gets subtitles.
    /// </summary>
    Bazarr = 2
}
