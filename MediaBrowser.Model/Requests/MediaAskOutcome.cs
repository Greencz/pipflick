namespace MediaBrowser.Model.Requests;

/// <summary>
/// What became of asking for something.
/// </summary>
public enum MediaAskOutcome
{
    /// <summary>
    /// There is no such film or series.
    /// </summary>
    NotFound = 0,

    /// <summary>
    /// Everything that was asked for is in the library already.
    /// </summary>
    AlreadyHere = 1,

    /// <summary>
    /// An administrator has to say yes first.
    /// </summary>
    WaitsForAnswer = 2,

    /// <summary>
    /// The disk is nearly full, so it waits until there is room.
    /// </summary>
    WaitsForSpace = 3,

    /// <summary>
    /// It is being looked for.
    /// </summary>
    OnItsWay = 4
}
