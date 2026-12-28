using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// A list of films and series somebody made, alone or together with friends.
/// </summary>
public class SavedList
{
    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name, or null to call it after the people in it.
    /// </summary>
    [MaxLength(100)]
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets when it was made.
    /// </summary>
    public DateTime DateCreated { get; set; }

    /// <summary>
    /// Gets the people who see and fill it.
    /// </summary>
    public ICollection<SavedListMember> Members { get; private set; } = new List<SavedListMember>();

    /// <summary>
    /// Gets what is in it.
    /// </summary>
    public ICollection<SavedListItem> Items { get; private set; } = new List<SavedListItem>();

    /// <summary>
    /// Gets what should be in it, but is not in the library yet.
    /// </summary>
    public ICollection<SavedListWish> Wishes { get; private set; } = new List<SavedListWish>();
}
