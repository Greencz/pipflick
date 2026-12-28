using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace MediaBrowser.Model.Notifications;

/// <summary>
/// What a person wants to hear about, and when.
/// </summary>
public record NotificationSettingsDto
{
    /// <summary>
    /// Gets the choices. What is missing stays as it comes.
    /// </summary>
    [Required]
    public IReadOnlyList<NotificationChoice> Choices { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether nothing is sent to the devices during the quiet hours.
    /// </summary>
    public bool HasQuietHours { get; init; } = true;

    /// <summary>
    /// Gets when the quiet hours begin, in the time of the device.
    /// </summary>
    public TimeOnly QuietFrom { get; init; } = new(23, 0);

    /// <summary>
    /// Gets when the quiet hours end.
    /// </summary>
    public TimeOnly QuietTo { get; init; } = new(8, 0);

    /// <summary>
    /// Gets a value indicating whether a group that starts now may be sent during the quiet hours.
    /// </summary>
    public bool GroupsMayDisturb { get; init; }

    /// <summary>
    /// Gets a value indicating whether chat messages are sent to the devices with their text.
    /// </summary>
    public bool ShowsChatText { get; init; }
}
