using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Notifications;

/// <summary>
/// Where a person wants to hear about something.
/// </summary>
/// <param name="Kind">What it is about.</param>
/// <param name="Bell">Whether the app shows it.</param>
/// <param name="Phone">Whether it is sent to their devices while the app is closed.</param>
public record NotificationChoice(NotificationKind Kind, bool Bell, bool Phone);
