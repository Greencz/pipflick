namespace MediaBrowser.Controller.Notifications;

/// <summary>
/// What became of a device that wants to show messages.
/// </summary>
public enum PushRegistrationResult
{
    /// <summary>
    /// It gets messages from now on.
    /// </summary>
    Saved = 0,

    /// <summary>
    /// The address does not belong to a known push service, or the keys are none.
    /// </summary>
    NotAllowed = 1,

    /// <summary>
    /// Somebody removed the device.
    /// </summary>
    Unknown = 2
}
