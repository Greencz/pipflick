using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Somebody who can be asked to watch together.
/// </summary>
public class WatchPersonDto
{
    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name of the user.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the person has the app open.
    /// </summary>
    public bool IsOnline { get; set; }
}
