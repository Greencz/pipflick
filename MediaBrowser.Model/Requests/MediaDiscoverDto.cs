using System.Collections.Generic;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// One page of films or series that are not here.
/// </summary>
/// <param name="Items">The films or series.</param>
/// <param name="HasMore">Whether there is another page.</param>
/// <param name="Genres">The genres to choose from.</param>
/// <param name="IsAnswering">Whether the film database answered.</param>
public record MediaDiscoverDto(IReadOnlyList<MediaSearchItemDto> Items, bool HasMore, IReadOnlyList<MediaGenreDto> Genres, bool IsAnswering);
