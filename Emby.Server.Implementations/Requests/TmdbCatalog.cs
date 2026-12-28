using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Providers.Plugins.Tmdb;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Asks TMDB with the access the server has for its own descriptions.
/// </summary>
public class TmdbCatalog : IMediaCatalog
{
    private readonly TmdbClientManager _tmdb;
    private readonly ILogger<TmdbCatalog> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbCatalog"/> class.
    /// </summary>
    /// <param name="tmdb">TMDB.</param>
    /// <param name="logger">The logger.</param>
    public TmdbCatalog(TmdbClientManager tmdb, ILogger<TmdbCatalog> logger)
    {
        _tmdb = tmdb;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<int, (int Episodes, DateTime? DateOut)>> GetSeasonsAsync(int tmdbId, CancellationToken cancellationToken)
    {
        try
        {
            var series = await _tmdb.GetSeriesAsync(tmdbId, null, null, null, cancellationToken).ConfigureAwait(false);
            return (series?.Seasons ?? []).DistinctBy(i => i.SeasonNumber).ToDictionary(i => i.SeasonNumber, i => (i.EpisodeCount, i.AirDate));
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning("TMDB did not answer: {Problem}", ex.Message);
            return new Dictionary<int, (int Episodes, DateTime? DateOut)>();
        }
    }
}
