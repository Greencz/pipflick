namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// What plays the address of a link.
/// </summary>
public enum WatchLinkKind
{
    /// <summary>
    /// A video file the browser plays by itself.
    /// </summary>
    File = 0,

    /// <summary>
    /// A stream cut into pieces, with a playlist.
    /// </summary>
    Stream = 1,

    /// <summary>
    /// The player of YouTube.
    /// </summary>
    YouTube = 2,

    /// <summary>
    /// The player of Vimeo.
    /// </summary>
    Vimeo = 3
}
