using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.RequestDtos;

/// <summary>
/// An answer to who asked for something that will not be downloaded.
/// </summary>
public class DeclineRequestDto
{
    /// <summary>
    /// Gets or sets why, or null.
    /// </summary>
    [MaxLength(300)]
    public string? Reason { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the files that came because of the request go too.
    /// </summary>
    public bool DeleteFiles { get; set; }
}
