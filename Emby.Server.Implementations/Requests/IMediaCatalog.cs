using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
}
