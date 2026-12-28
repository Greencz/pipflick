using System.Collections.Generic;
using MediaBrowser.Model.Requests;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// One page of the film database.
/// </summary>
/// <param name="Items">The films or series.</param>
/// <param name="HasMore">Whether there is another page.</param>
/// <param name="Genres">The genres to choose from.</param>
public sealed record CatalogPage(IReadOnlyList<CatalogMedia> Items, bool HasMore, IReadOnlyList<MediaGenreDto> Genres);
