namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// What became of a suggestion.
/// </summary>
public enum WatchSuggestionResult
{
    /// <summary>
    /// The group can vote about it.
    /// </summary>
    Ok = 0,

    /// <summary>
    /// The user is not in the group, or there is no such title for them.
    /// </summary>
    NotFound = 1,

    /// <summary>
    /// Somebody in the group may not watch it. Nobody is told who.
    /// </summary>
    NotForEverybody = 2,

    /// <summary>
    /// The user suggested as many as one person can.
    /// </summary>
    TooMany = 3
}
