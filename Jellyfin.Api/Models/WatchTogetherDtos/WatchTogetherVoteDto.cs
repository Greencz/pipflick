namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// What somebody thinks of a suggestion.
/// </summary>
public class WatchTogetherVoteDto
{
    /// <summary>
    /// Gets or sets a value indicating whether they would watch it.
    /// </summary>
    public bool IsWanted { get; set; }
}
