namespace MediaBrowser.Model.Requests;

/// <summary>
/// What films or series have to be like. Nothing means that anything goes.
/// </summary>
/// <param name="Genre">The number of a genre.</param>
/// <param name="YearFrom">The first year.</param>
/// <param name="YearTo">The last year.</param>
/// <param name="MinutesFrom">How long a film or an episode is at least.</param>
/// <param name="MinutesTo">How long a film or an episode is at most.</param>
/// <param name="Rating">The rating it has at least, from 1 to 9.</param>
/// <param name="OriginalLanguage">The language it was made in, like "cs".</param>
public record MediaDiscoverFilter(
    int? Genre = null,
    int? YearFrom = null,
    int? YearTo = null,
    int? MinutesFrom = null,
    int? MinutesTo = null,
    int? Rating = null,
    string? OriginalLanguage = null);
