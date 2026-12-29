using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.ConnectedAppsDtos;

/// <summary>
/// Which subtitles should come by themselves with everything new.
/// </summary>
public class SaveSubtitleSetupDto
{
    /// <summary>
    /// Gets or sets the languages, as tags or ISO 639 codes.
    /// </summary>
    [Required]
    [MinLength(1)]
    [MaxLength(8)]
    public IReadOnlyList<string> Languages { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets a value indicating whether subtitles translated by a machine are found too.
    /// </summary>
    public bool IsMachineTranslated { get; set; }
}
