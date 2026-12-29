namespace Jellyfin.Api.Models.ConnectedAppsDtos;

/// <summary>
/// One connected app, as the settings page sees it.
/// </summary>
public class ConnectedAppDto
{
    /// <summary>
    /// Gets or sets the address.
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a new key. It is never filled in by the server, and leaving it out keeps the saved one.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a key is saved.
    /// </summary>
    public bool HasApiKey { get; set; }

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
