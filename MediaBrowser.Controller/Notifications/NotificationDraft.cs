using System;
using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Notifications;

namespace MediaBrowser.Controller.Notifications;

/// <summary>
/// Something people should hear about.
/// </summary>
public record NotificationDraft
{
    /// <summary>
    /// Gets what people can switch off to get no more of these.
    /// </summary>
    public required NotificationKind Kind { get; init; }

    /// <summary>
    /// Gets what happened.
    /// </summary>
    public required NotificationEvent Event { get; init; }

    /// <summary>
    /// Gets who should hear about it. Whoever did it is left out.
    /// </summary>
    public required IReadOnlyCollection<Guid> UserIds { get; init; }

    /// <summary>
    /// Gets what it is about, see <see cref="NotificationTopics"/>.
    /// As long as it is not read, something new about the same takes its place.
    /// </summary>
    public required string Topic { get; init; }

    /// <summary>
    /// Gets who did it, or null.
    /// </summary>
    public Guid? ActorId { get; init; }

    /// <summary>
    /// Gets what it is about.
    /// </summary>
    public NotificationDetails Details { get; init; } = new();

    /// <summary>
    /// Gets a value indicating whether it is counted together with what is not read yet about the same.
    /// </summary>
    public bool AddsUp { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is sent in quiet hours too. Only for what the person said yes to.
    /// </summary>
    public bool IsExpected { get; init; }
}
