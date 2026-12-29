namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// What became of a reaction.
/// </summary>
public enum WatchReactionResult
{
    /// <summary>
    /// Everybody who is watching got it.
    /// </summary>
    Sent = 0,

    /// <summary>
    /// The device is not watching with a group.
    /// </summary>
    NotWatching = 1,

    /// <summary>
    /// The person sent too many in a short time.
    /// </summary>
    TooMany = 2
}
