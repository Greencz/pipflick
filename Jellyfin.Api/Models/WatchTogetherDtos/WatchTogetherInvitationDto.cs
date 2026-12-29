namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// The code of an invitation. It travels in the body, because addresses end up in logs.
/// </summary>
public class WatchTogetherInvitationDto
{
    /// <summary>
    /// Gets or sets the code.
    /// </summary>
    public string? Code { get; set; }
}
