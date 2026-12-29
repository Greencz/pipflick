using System;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// When a group wants to meet.
/// </summary>
public class WatchTogetherPlanDto
{
    /// <summary>
    /// Gets or sets when it starts.
    /// </summary>
    [Required]
    public DateTime StartsAt { get; set; }

    /// <summary>
    /// Gets or sets what to watch. Without it, the group chooses until then.
    /// </summary>
    public WatchTogetherPickDto? Pick { get; set; }
}
