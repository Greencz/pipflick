namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// Where one connected app is and how to use it.
/// </summary>
public class ConnectedAppOptions
{
    /// <summary>
    /// Gets or sets the address, without a slash at the end.
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the key. It is never sent to a browser.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the id of the quality profile new films or series get.
    /// </summary>
    public int? QualityProfileId { get; set; }

    /// <summary>
    /// Gets or sets the folder new films or series go to.
    /// </summary>
    public string? RootFolder { get; set; }

    /// <summary>
    /// Gets or sets the id of the language profile films and series without one get. Only for Bazarr.
    /// </summary>
    public int? LanguageProfileId { get; set; }
}
