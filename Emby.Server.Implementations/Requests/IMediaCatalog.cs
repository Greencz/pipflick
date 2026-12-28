using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// The film database the server already uses for descriptions and posters.
/// </summary>
public interface IMediaCatalog
{
    /// <summary>
    /// Gets how many episodes the seasons of a series have.
    /// </summary>
    /// <param name="tmdbId">The number of the series at TMDB.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of episodes and the first day of every season, or nothing when it is not known.</returns>
    Task<IReadOnlyDictionary<int, (int Episodes, DateTime? DateOut)>> GetSeasonsAsync(int tmdbId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets films or series to look through.
    /// </summary>
    /// <param name="kind">Whether films or series are wanted.</param>
    /// <param name="list">Which of them.</param>
    /// <param name="genre">The number of a genre, or null for all of them.</param>
    /// <param name="page">Which page, starting with 1.</param>
    /// <param name="language">The language of titles and descriptions, like "cs".</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page, or null when the film database does not answer.</returns>
    Task<CatalogPage?> DiscoverAsync(MediaRequestKind kind, MediaDiscoverList list, int? genre, int page, string language, CancellationToken cancellationToken);
}
