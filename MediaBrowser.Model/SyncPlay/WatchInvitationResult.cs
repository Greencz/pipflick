namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// How it went with an invitation.
/// </summary>
public enum WatchInvitationResult
{
    /// <summary>
    /// It worked.
    /// </summary>
    Ok = 0,

    /// <summary>
    /// It expired, was switched off, its group is gone, or it never existed. Nobody is told which of these.
    /// </summary>
    NotValid = 1,

    /// <summary>
    /// The user tried too many wrong codes.
    /// </summary>
    TooManyTries = 2,

    /// <summary>
    /// The user may not see what the group is watching.
    /// </summary>
    NoAccess = 3,

    /// <summary>
    /// The group has as many invitations as it can have.
    /// </summary>
    TooMany = 4
}
