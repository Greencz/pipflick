using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// Ends the vote of a group.
/// </summary>
public class WatchTogetherDecisionDto
{
    /// <summary>
    /// Gets or sets the ids of the suggestions that lead on the screen of whoever ends it.
    /// </summary>
    [Required]
    public IReadOnlyList<Guid> LeadingIds { get; set; } = [];
}
