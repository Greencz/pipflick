using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// A film or series in a <see cref="SavedList"/>.
/// </summary>
public class SavedListItem
{
    /// <summary>
    /// Gets or sets the id of the list.
    /// </summary>
    public Guid ListId { get; set; }

    /// <summary>
    /// Gets or sets the id of the film or series. It may be missing for a while, for example when a disk is unplugged.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets who saved it.
    /// </summary>
    public Guid AddedBy { get; set; }

    /// <summary>
    /// Gets or sets when it was saved.
    /// </summary>
    public DateTime DateAdded { get; set; }
}
