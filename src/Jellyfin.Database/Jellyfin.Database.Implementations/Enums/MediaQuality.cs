namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// How sharp a film or series is, in steps people know.
/// </summary>
public enum MediaQuality
{
    /// <summary>
    /// Like a DVD, less than 720 lines.
    /// </summary>
    Sd = 0,

    /// <summary>
    /// 720 lines.
    /// </summary>
    Hd = 1,

    /// <summary>
    /// 1080 lines.
    /// </summary>
    FullHd = 2,

    /// <summary>
    /// 2160 lines.
    /// </summary>
    Uhd = 3
}
