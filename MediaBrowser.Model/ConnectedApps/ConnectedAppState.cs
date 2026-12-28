namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// How the last try to reach a connected app went.
/// </summary>
public enum ConnectedAppState
{
    /// <summary>
    /// It answers and accepts the key.
    /// </summary>
    Connected = 0,

    /// <summary>
    /// No address or key was entered.
    /// </summary>
    NotSet = 1,

    /// <summary>
    /// Nothing answers at the address.
    /// </summary>
    Unreachable = 2,

    /// <summary>
    /// It answers, but refuses the key.
    /// </summary>
    WrongKey = 3,

    /// <summary>
    /// Something else answers at the address.
    /// </summary>
    WrongApp = 4,

    /// <summary>
    /// It answers with an error.
    /// </summary>
    Error = 5
}
