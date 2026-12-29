using System;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// Somebody would watch a <see cref="WatchGroupSuggestion"/>.
/// </summary>
public class WatchGroupVote
{
    /// <summary>
    /// Gets or sets the id of the suggestion.
    /// </summary>
    public Guid SuggestionId { get; set; }

    /// <summary>
    /// Gets or sets the suggestion.
    /// </summary>
    public WatchGroupSuggestion? Suggestion { get; set; }

    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the user.
    /// </summary>
    public User? User { get; set; }
}
