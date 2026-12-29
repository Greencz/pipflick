using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// How requests are treated.
/// </summary>
public class MediaRequestsOptions
{
    /// <summary>
    /// The name of the configuration.
    /// </summary>
    public const string ConfigurationKey = "mediarequests";

    /// <summary>
    /// Gets or sets a value indicating whether an administrator has to say yes before anything is downloaded.
    /// </summary>
    public bool NeedsApproval { get; set; }

    /// <summary>
    /// Gets or sets how many gigabytes have to stay free on the disk. Zero turns it off.
    /// </summary>
    public int KeepFreeGigabytes { get; set; } = 50;

    /// <summary>
    /// Gets or sets the qualities people can choose.
    /// </summary>
    public MediaQuality[] Qualities { get; set; } = [MediaQuality.Hd, MediaQuality.FullHd];

    /// <summary>
    /// Gets or sets the quality that is chosen unless somebody changes it, or null for the one that is set in Radarr or Sonarr.
    /// </summary>
    public MediaQuality? UsualQuality { get; set; }
}
