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
    Device = 3
}
