using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.SocialDtos;

/// <summary>
/// How a list should be.
/// </summary>
public class SaveListDto
{
    /// <summary>
    /// Gets or sets the name, or null to call it after the people in it.
    /// </summary>
    [MaxLength(100)]
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the friends who see and fill it too.
    /// </summary>
    public IReadOnlyList<Guid> UserIds { get; set; } = [];
}
