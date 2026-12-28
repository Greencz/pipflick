namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// What the push service said.
/// </summary>
public enum PushResult
{
    /// <summary>
    /// It passes the message on.
    /// </summary>
    Sent = 0,

    /// <summary>
    /// Not now. It is worth trying again.
    /// </summary>
    Later = 1,

    /// <summary>
    /// It does not want this message.
    /// </summary>
    Refused = 2,

    /// <summary>
    /// The device is gone for good.
    /// </summary>
    Gone = 3
}
