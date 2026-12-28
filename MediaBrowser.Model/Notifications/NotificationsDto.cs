using System.Collections.Generic;

namespace MediaBrowser.Model.Notifications;

/// <summary>
/// What the bell shows.
/// </summary>
/// <param name="Items">The notifications, the latest first.</param>
/// <param name="UnreadCount">How many are not read yet, also of those that are not in here.</param>
/// <param name="HasMore">Whether there are older ones.</param>
public record NotificationsDto(IReadOnlyList<NotificationDto> Items, int UnreadCount, bool HasMore);
