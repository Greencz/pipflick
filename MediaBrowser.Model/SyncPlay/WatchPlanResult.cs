namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// What became of a plan.
/// </summary>
public enum WatchPlanResult
{
    /// <summary>
    /// The group knows about it.
    /// </summary>
    Ok = 0,

    /// <summary>
    /// The user is not in this group, or there is no such title for them.
    /// </summary>
    NotFound = 1,

    /// <summary>
    /// Somebody in the group may not watch the title.
    /// </summary>
    NotForEverybody = 2,

    /// <summary>
    /// The time is over, or too far away.
    /// </summary>
    BadTime = 3
}
