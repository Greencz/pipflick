using System;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Something a <see cref="WatchGroup"/> could watch: a title from the library, or an address from the internet.
/// </summary>
public abstract class WatchPick
{
    /// <summary>
    /// Gets or sets the id of the library item, or null for an address.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets the address. Only the browsers of the members open it, never the server.
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// Gets or sets what plays the address.
    /// </summary>
    public WatchLinkKind? LinkKind { get; set; }

    /// <summary>
    /// Gets or sets the title of the address. Titles from the library are looked up, because not everybody may see them.
    /// </summary>
    public string? LinkTitle { get; set; }

    /// <summary>
    /// Gets or sets the running time of the address, if it is known.
    /// </summary>
    public long? LinkRunTimeTicks { get; set; }
}
