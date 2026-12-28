namespace MediaBrowser.Controller.Requests;

/// <summary>
/// What became of cancelling a request.
/// </summary>
public enum MediaRemoveResult
{
    /// <summary>
    /// The user has no such request.
    /// </summary>
    NotFound = 0,

    /// <summary>
    /// It is gone.
    /// </summary>
    Removed = 1,

    /// <summary>
    /// Nothing was changed, because the files that should be deleted were here before or others want them.
    /// </summary>
    FilesAreNotOurs = 2
}
