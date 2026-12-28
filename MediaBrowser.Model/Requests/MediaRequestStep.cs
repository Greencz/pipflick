namespace MediaBrowser.Model.Requests;

/// <summary>
/// What is happening with something that is on its way.
/// </summary>
public enum MediaRequestStep
{
    /// <summary>
    /// Nothing is known about it.
    /// </summary>
    None = 0,

    /// <summary>
    /// It is not out yet, so there is nothing to look for.
    /// </summary>
    NotOutYet = 1,

    /// <summary>
    /// It is being looked for.
    /// </summary>
    Searching = 2,

    /// <summary>
    /// It was found and waits for its turn.
    /// </summary>
    Queued = 3,

    /// <summary>
    /// It is being downloaded.
    /// </summary>
    Downloading = 4,

    /// <summary>
    /// It is downloaded and being put into the library.
    /// </summary>
    Importing = 5
}
