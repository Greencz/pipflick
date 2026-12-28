using MediaBrowser.Model.Notifications;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// What is sent to a device. The app on it finds the words.
/// </summary>
/// <param name="Tag">What it is about. A later one takes the place of an earlier one.</param>
/// <param name="Notification">What to show, or null to take it back.</param>
/// <param name="IsInBell">Whether an open app shows it as well.</param>
public record PushPayload(string Tag, NotificationDto? Notification, bool IsInBell = false);
