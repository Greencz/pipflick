namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// How long an address plays, as seen by a browser.
/// </summary>
public class WatchTogetherRunTimeDto
{
    /// <summary>
    /// Gets or sets the running time.
    /// </summary>
    public long RunTimeTicks { get; set; }
}
