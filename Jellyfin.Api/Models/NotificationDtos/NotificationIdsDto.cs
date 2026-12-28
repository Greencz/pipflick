using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.NotificationDtos;

/// <summary>
/// Some notifications.
/// </summary>
public class NotificationIdsDto
{
    /// <summary>
    /// Gets or sets which ones, or null for all of them.
    /// </summary>
    [MaxLength(200)]
    public IReadOnlyList<long>? Ids { get; set; }
}
