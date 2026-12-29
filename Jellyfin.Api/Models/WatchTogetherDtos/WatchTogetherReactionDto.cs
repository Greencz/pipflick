using System.ComponentModel.DataAnnotations;
using MediaBrowser.Model.SyncPlay;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// A reaction to send.
/// </summary>
public class WatchTogetherReactionDto
{
    /// <summary>
    /// Gets or sets the reaction.
    /// </summary>
    [Required]
    [EnumDataType(typeof(WatchReaction))]
    public WatchReaction? Reaction { get; set; }
}
