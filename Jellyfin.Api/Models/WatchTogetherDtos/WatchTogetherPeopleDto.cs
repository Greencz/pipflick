using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// The people to watch with.
/// </summary>
public class WatchTogetherPeopleDto
{
    /// <summary>
    /// Gets or sets the ids of the users.
    /// </summary>
    [Required]
    public IReadOnlyList<Guid> UserIds { get; set; } = [];
}
