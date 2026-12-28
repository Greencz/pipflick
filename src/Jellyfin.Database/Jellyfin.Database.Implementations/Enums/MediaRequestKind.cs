namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// What somebody can ask for.
/// </summary>
public enum MediaRequestKind
{
    /// <summary>
    /// A film, known by its number at TMDB.
    /// </summary>
    Movie = 0,

    /// <summary>
    /// A series, known by its number at TheTVDB.
    /// </summary>
    Series = 1
}
