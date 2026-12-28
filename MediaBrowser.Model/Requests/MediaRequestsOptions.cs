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
}
