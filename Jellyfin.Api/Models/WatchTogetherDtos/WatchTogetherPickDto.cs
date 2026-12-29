using System;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// Something to watch together: one of the two.
/// </summary>
public class WatchTogetherPickDto
{
    /// <summary>
    /// Gets or sets the id of a title from the library.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets an address.
    /// </summary>
    public WatchTogetherLinkDto? Link { get; set; }
}
