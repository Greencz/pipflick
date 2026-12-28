using System.ComponentModel.DataAnnotations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// An address to watch together.
/// </summary>
public class WatchTogetherLinkDto
{
    /// <summary>
    /// Gets or sets the address.
    /// </summary>
    [Required]
    [MaxLength(WatchGroupLink.MaxUrlLength)]
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets what plays it.
    /// </summary>
    [EnumDataType(typeof(WatchLinkKind))]
    public WatchLinkKind Kind { get; set; }

    /// <summary>
    /// Gets or sets the title.
    /// </summary>
    [MaxLength(1000)]
    public string? Title { get; set; }

    /// <summary>
    /// Gets or sets the running time, if the browser knows it.
    /// </summary>
    public long? RunTimeTicks { get; set; }
}
