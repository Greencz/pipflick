using System;
using Jellyfin.Database.Implementations.Enums;

namespace Jellyfin.Database.Implementations.Entities;

/// <summary>
/// What was changed in Radarr or Sonarr because somebody asked for a title. Cancelling undoes this and nothing else.
/// </summary>
public class MediaDownload
{
    /// <summary>
    /// Gets or sets whether it is a film or a series.
    /// </summary>
    public MediaRequestKind Kind { get; set; }

    /// <summary>
    /// Gets or sets its number at TMDB for a film or at TheTVDB for a series.
    /// </summary>
    public int ExternalId { get; set; }

    /// <summary>
    /// Gets or sets its id in Radarr or Sonarr. When it is another one there now, somebody added it anew and it is not ours.
    /// </summary>
    public int AppId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it was not in Radarr or Sonarr before.
    /// </summary>
    public bool WasAdded { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it was there, but not looked for.
    /// </summary>
    public bool WasTurnedOn { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether new seasons were not looked for before.
    /// </summary>
    public bool WereNewSeasonsTurnedOn { get; set; }

    /// <summary>
    /// Gets or sets the seasons that were not looked for before, like "1,3".
    /// </summary>
    public string? SeasonsTurnedOn { get; set; }

    /// <summary>
    /// Gets or sets the seasons that were marked in a series that was turned off, like "1,3", to mark them again afterwards.
    /// </summary>
    public string? SeasonsMarkedBefore { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the library had something of it before, which must never be deleted.
    /// </summary>
    public bool WasInLibrary { get; set; }

    /// <summary>
    /// Gets or sets when it was last looked for.
    /// </summary>
    public DateTime DateSearched { get; set; }
}
