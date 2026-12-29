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
    Error = 5,

    /// <summary>
    /// What was typed is no address.
    /// </summary>
    NoAddress = 6,

    /// <summary>
    /// Nobody in the network has this name.
    /// </summary>
    UnknownName = 7,

    /// <summary>
    /// The address means the computer itself, which in a container is only the container.
    /// </summary>
    OwnContainer = 8,

    /// <summary>
    /// Nothing came back in time.
    /// </summary>
    TooSlow = 9,

    /// <summary>
    /// There is no https at this address, only http.
    /// </summary>
    NoHttps = 10,

    /// <summary>
    /// The certificate is not valid for this address.
    /// </summary>
    BadCertificate = 11,

    /// <summary>
    /// Something in front of it sends visitors somewhere else, for example to a page to sign in.
    /// </summary>
    SentElsewhere = 12,

    /// <summary>
    /// It is the right app, but too old.
    /// </summary>
    TooOld = 13,

    /// <summary>
    /// The saved key is only used for the computer it was saved for, so it has to be entered again.
    /// </summary>
    KeyNeeded = 14
}
