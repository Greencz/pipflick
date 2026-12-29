namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// What people can switch on and off separately. The numbers are saved, so they never change.
/// </summary>
public enum NotificationKind
{
    /// <summary>
    /// Somebody starts watching with you, or invites you.
    /// </summary>
    Group = 0,

    /// <summary>
    /// What became of the films and series you asked for.
    /// </summary>
    Request = 1,

    /// <summary>
    /// A new episode of a series you watch.
    /// </summary>
    NewEpisode = 2,

    /// <summary>
    /// Somebody wants to be your friend, or said yes.
    /// </summary>
    Friend = 3,

    /// <summary>
    /// A friend put something on a list you share.
    /// </summary>
    List = 4,

    /// <summary>
    /// Somebody wrote in the chat of a group.
    /// </summary>
    Chat = 5,

    /// <summary>
    /// What others ask for. Only for administrators.
    /// </summary>
    AdminRequest = 6,

    /// <summary>
    /// The disk is nearly full. Only for administrators.
    /// </summary>
    AdminDisk = 7,

    /// <summary>
    /// When a group meets to watch something.
    /// </summary>
    Plan = 8,

    /// <summary>
    /// A connected app stopped working. Only for administrators.
    /// </summary>
    AdminApps = 9
}
