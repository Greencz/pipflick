namespace MediaBrowser.Model.Notifications;

/// <summary>
/// Tells every open app of a person what changed at the bell.
/// </summary>
/// <param name="UnreadCount">How many are not read yet.</param>
/// <param name="Added">What is new, or null.</param>
public record NotificationUpdate(int UnreadCount, NotificationDto? Added = null);
