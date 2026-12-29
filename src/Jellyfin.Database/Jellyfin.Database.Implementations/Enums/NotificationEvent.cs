namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// What exactly happened. The numbers are saved, so they never change.
/// Something new needs a value here, a place in <see cref="NotificationKind"/> and a text in the web app (features/notifications/describe.ts).
/// </summary>
public enum NotificationEvent
{
    /// <summary>
    /// A message somebody sent themselves to try it out.
    /// </summary>
    Test = 0,

    /// <summary>
    /// Somebody invites you to a group.
    /// </summary>
    GroupInvited = 1,

    /// <summary>
    /// A group you are in started watching.
    /// </summary>
    GroupStarted = 2,

    /// <summary>
    /// Somebody wrote in the chat of a group.
    /// </summary>
    ChatMessage = 3,

    /// <summary>
    /// An administrator said yes to a request.
    /// </summary>
    RequestApproved = 4,

    /// <summary>
    /// An administrator said no to a request.
    /// </summary>
    RequestDeclined = 5,

    /// <summary>
    /// The first episodes of a request are here.
    /// </summary>
    RequestPartlyHere = 6,

    /// <summary>
    /// All of a request is here.
    /// </summary>
    RequestHere = 7,

    /// <summary>
    /// A request does not get any further.
    /// </summary>
    RequestStuck = 8,

    /// <summary>
    /// Somebody asks and waits for an administrator.
    /// </summary>
    RequestAsked = 9,

    /// <summary>
    /// Somebody asked and it is being downloaded.
    /// </summary>
    RequestStarted = 10,

    /// <summary>
    /// Nothing is downloaded because the disk is nearly full.
    /// </summary>
    DiskFull = 11,

    /// <summary>
    /// Somebody wants to be your friend.
    /// </summary>
    FriendAsked = 12,

    /// <summary>
    /// Somebody said yes to being your friend.
    /// </summary>
    FriendAccepted = 13,

    /// <summary>
    /// There are new episodes of a series.
    /// </summary>
    NewEpisodes = 14,

    /// <summary>
    /// A friend put something on a shared list.
    /// </summary>
    ListAdded = 15,

    /// <summary>
    /// Somebody came into a group with your invitation.
    /// </summary>
    GroupJoined = 16,

    /// <summary>
    /// A group started to choose what to watch.
    /// </summary>
    ChoiceStarted = 17,

    /// <summary>
    /// Somebody wants to meet at a certain time.
    /// </summary>
    PlanMade = 18,

    /// <summary>
    /// The time or the title is another one now.
    /// </summary>
    PlanChanged = 19,

    /// <summary>
    /// The group does not meet after all.
    /// </summary>
    PlanCancelled = 20,

    /// <summary>
    /// It starts in a moment.
    /// </summary>
    PlanSoon = 21,

    /// <summary>
    /// Somebody comes.
    /// </summary>
    PlanAccepted = 22,

    /// <summary>
    /// Somebody does not come.
    /// </summary>
    PlanDeclined = 23,

    /// <summary>
    /// A connected app that worked does not answer any more.
    /// </summary>
    AppStopped = 24,

    /// <summary>
    /// Somebody else chose another quality for what you wait for.
    /// </summary>
    RequestQualityChanged = 25
}
