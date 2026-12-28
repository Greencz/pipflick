using System;
using Jellyfin.Database.Implementations.Entities;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// One message to one device.
/// </summary>
/// <param name="Device">The device.</param>
/// <param name="Payload">The message.</param>
/// <param name="IsUrgent">Whether it should wake a sleeping phone at once.</param>
/// <param name="KeepFor">How long the push service keeps it for a device that is off.</param>
public record PushJob(PushDevice Device, PushPayload Payload, bool IsUrgent, TimeSpan KeepFor);
