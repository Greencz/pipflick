using System.ComponentModel.DataAnnotations;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// The settings of a group.
/// </summary>
public class WatchTogetherSettingsDto
{
    /// <summary>
    /// Gets or sets the name, or null to call the group after its members.
    /// </summary>
    [MaxLength(100)]
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets what happens when somebody falls behind.
    /// </summary>
    [EnumDataType(typeof(WatchGroupBehindMode))]
    public WatchGroupBehindMode BehindMode { get; set; }
}
