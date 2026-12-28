using System;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Notifications;

/// <summary>
/// Something a person should hear about.
/// </summary>
/// <param name="Id">The id. Later ones are higher.</param>
/// <param name="Kind">What the person can switch off to get no more of these.</param>
/// <param name="Event">What happened.</param>
/// <param name="Who">The name of who did it, or null.</param>
/// <param name="Details">What it is about.</param>
/// <param name="Date">When it happened.</param>
/// <param name="IsRead">Whether the person read it.</param>
/// <param name="Tag">What the system calls it, so that something new about the same takes its place.</param>
public record NotificationDto(
    long Id,
    NotificationKind Kind,
    NotificationEvent Event,
    string? Who,
    NotificationDetails Details,
    DateTime Date,
    bool IsRead,
    string Tag);
