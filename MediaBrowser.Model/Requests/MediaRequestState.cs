namespace MediaBrowser.Model.Requests;

/// <summary>
/// How far a film or series somebody asked for is.
/// </summary>
public enum MediaRequestState
{
    /// <summary>
    /// Nobody asked for it.
    /// </summary>
    None = 0,

    /// <summary>
    /// It waits for an administrator to say yes.
    /// </summary>
    Waiting = 1,

    /// <summary>
    /// An administrator said no.
    /// </summary>
    Declined = 2,

    /// <summary>
    /// It is being looked for or downloaded.
    /// </summary>
    OnItsWay = 3,

    /// <summary>
    /// It is in the library.
    /// </summary>
    Arrived = 4
}
