using System;
using System.Collections.Generic;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Something a member of a <see cref="WatchGroup"/> wants to watch with the others. The group votes about it.
/// </summary>
public class WatchGroupSuggestion : WatchPick
{
    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the id of the group.
    /// </summary>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the group.
    /// </summary>
    public WatchGroup? Group { get; set; }

    /// <summary>
    /// Gets or sets who suggested it.
    /// </summary>
    public Guid SuggestedBy { get; set; }

    /// <summary>
    /// Gets or sets the user who suggested it.
    /// </summary>
    public User? Suggester { get; set; }

    /// <summary>
    /// Gets or sets when it was suggested.
    /// </summary>
    public DateTime DateAdded { get; set; }

    /// <summary>
    /// Gets or sets when it won the vote, or null as long as nothing is decided.
    /// </summary>
    public DateTime? DateWon { get; set; }

    /// <summary>
    /// Gets who would watch it.
    /// </summary>
    public ICollection<WatchGroupVote> Votes { get; } = [];
}
