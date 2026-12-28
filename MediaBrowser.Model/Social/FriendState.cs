namespace MediaBrowser.Model.Social;

/// <summary>
/// How two people are connected.
/// </summary>
public enum FriendState
{
    /// <summary>
    /// Not at all.
    /// </summary>
    None = 0,

    /// <summary>
    /// They are friends.
    /// </summary>
    Friend = 1,

    /// <summary>
    /// You asked and wait for the answer.
    /// </summary>
    YouAsked = 2,

    /// <summary>
    /// The other one asked and waits for your answer.
    /// </summary>
    AskedYou = 3
}
