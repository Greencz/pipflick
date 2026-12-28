using System.ComponentModel.DataAnnotations;
using Jellyfin.Database.Implementations.Entities;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// A chat message to send.
/// </summary>
public class WatchTogetherMessageDto
{
    /// <summary>
    /// Gets or sets the text.
    /// </summary>
    [Required]
    [MaxLength(WatchGroupMessage.MaxLength)]
    public required string Text { get; set; }
}
