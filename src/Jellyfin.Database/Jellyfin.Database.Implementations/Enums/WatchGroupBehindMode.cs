namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// What a group does when somebody falls behind.
/// </summary>
public enum WatchGroupBehindMode
{
    /// <summary>
    /// Everybody pauses until all are together again.
    /// </summary>
    PauseEveryone = 0,

    /// <summary>
    /// The others keep watching and the person behind catches up by playing a little faster.
    /// </summary>
    CatchUp = 1,

    /// <summary>
    /// Nothing happens, it only shows.
    /// </summary>
    ShowOnly = 2
}
