namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Why somebody who watches together falls behind.
/// </summary>
public enum WatchDelayReason
{
    /// <summary>
    /// Nothing is in the way.
    /// </summary>
    None = 0,

    /// <summary>
    /// The film arrives too slowly.
    /// </summary>
    Connection = 1,

    /// <summary>
    /// The server converts the film too slowly.
    /// </summary>
    Server = 2,

    /// <summary>
    /// The film is there, but the device can't show it in time.
    /// </summary>
    Device = 3,

    /// <summary>
    /// The video should run but does not, most likely because of an advertisement.
    /// </summary>
    Ad = 4,

    /// <summary>
    /// The video can't be played there.
    /// </summary>
    Error = 5,

    /// <summary>
    /// The browser wants a tap before it plays anything.
    /// </summary>
    Blocked = 6,

    /// <summary>
    /// Somebody is still writing on another page, and comes in after that. The group goes on without them.
    /// </summary>
    Writing = 7
}
