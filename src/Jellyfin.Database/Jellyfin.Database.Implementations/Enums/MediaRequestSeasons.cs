namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// How much of a series somebody asked for.
/// </summary>
public enum MediaRequestSeasons
{
    /// <summary>
    /// Everything, and what is still to come.
    /// </summary>
    All = 0,

    /// <summary>
    /// Only the first season.
    /// </summary>
    First = 1,

    /// <summary>
    /// Only the latest season.
    /// </summary>
    Latest = 2
}
