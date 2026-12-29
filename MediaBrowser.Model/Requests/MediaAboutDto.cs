using System.Collections.Generic;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// What helps to decide whether to watch a film or series.
/// </summary>
/// <param name="Genres">The names of its genres.</param>
/// <param name="Rating">What people think of it, from 0 to 10, or null when too few of them said so.</param>
/// <param name="Minutes">How long the film or an episode is.</param>
/// <param name="OriginalLanguage">The language it was made in, like "cs".</param>
/// <param name="Directors">Who directed the film or created the series.</param>
/// <param name="Actors">The main actors.</param>
/// <param name="TrailerId">The trailer at YouTube.</param>
public record MediaAboutDto(
    IReadOnlyList<string> Genres,
    double? Rating,
    int? Minutes,
    string? OriginalLanguage,
    IReadOnlyList<string> Directors,
    IReadOnlyList<string> Actors,
    string? TrailerId);
