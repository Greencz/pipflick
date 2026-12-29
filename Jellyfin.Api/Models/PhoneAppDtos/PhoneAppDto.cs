using System.Collections.Generic;

namespace Jellyfin.Api.Models.PhoneAppDtos;

/// <summary>
/// The Android app this server gives to people.
/// </summary>
public class PhoneAppDto
{
    /// <summary>
    /// Gets or sets the version as people read it.
    /// </summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the number Android compares. An update has a higher one.
    /// </summary>
    public long VersionCode { get; set; }

    /// <summary>
    /// Gets or sets the name Android knows the app by.
    /// </summary>
    public string Package { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the size of the file in bytes.
    /// </summary>
    public long Size { get; set; }

    /// <summary>
    /// Gets or sets the SHA-256 of the file.
    /// </summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets what is new in it, by language.
    /// </summary>
    public IReadOnlyDictionary<string, string> WhatsNew { get; set; } = new Dictionary<string, string>();
}
