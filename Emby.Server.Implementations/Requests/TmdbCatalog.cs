using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AsyncKeyedLock;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;
using MediaBrowser.Providers.Plugins.Tmdb;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TMDbLib.Client;
using TMDbLib.Objects.Discover;
using TMDbLib.Objects.General;
using TMDbLib.Objects.Movies;
using TMDbLib.Objects.Search;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Asks TMDB with the access the server has for its own descriptions.
/// </summary>
public sealed class TmdbCatalog : IMediaCatalog, IDisposable
{
    private const string PosterAddress = "https://image.tmdb.org/t/p/w342";
    private const int LastPage = 10;
    private const int NewDays = 100;
    private const int SoonDays = 270;

    // So that names nobody knows don't get between the others
    private const int FewVotes = 50;

    // News, talk shows and soaps come every day, and nobody downloads them
    private static readonly int[] _dailyGenres = [10763, 10766, 10767];
    private static readonly TimeSpan _keepLists = TimeSpan.FromHours(6);
    private static readonly TimeSpan _keepNumbers = TimeSpan.FromDays(30);

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 20_000 });
    private readonly AsyncKeyedLocker<string> _locks = new();
    private readonly Lazy<TMDbClient> _client = new(CreateClient);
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
        catch (Exception ex) when (IsSilence(ex, cancellationToken))
        {
            _logger.LogWarning("TMDB did not answer: {Problem}", ex.Message);
            return new Dictionary<int, (int Episodes, DateTime? DateOut)>();
        }
    }

    /// <inheritdoc />
    public async Task<CatalogPage?> DiscoverAsync(MediaRequestKind kind, MediaDiscoverList list, int? genre, int page, string language, CancellationToken cancellationToken)
    {
        page = Math.Clamp(page, 1, LastPage);
        try
        {
            var genres = await KeepAsync(
                FormattableString.Invariant($"genres {kind} {language}"),
                _keepLists,
                async () => await ReadGenresAsync(kind, language, cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
            if (genre is not null && genres.All(i => i.Id != genre))
            {
                genre = null;
            }

            var (items, hasMore) = await KeepAsync(
                FormattableString.Invariant($"{kind} {list} {genre} {page} {language}"),
                _keepLists,
                () => kind == MediaRequestKind.Movie ? ReadMoviesAsync(list, genre, page, language, cancellationToken) : ReadSeriesAsync(list, genre, page, language, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            return new CatalogPage(items, hasMore, genres);
        }
        catch (Exception ex) when (IsSilence(ex, cancellationToken))
        {
            _logger.LogWarning("TMDB did not answer: {Problem}", ex.Message);
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _cache.Dispose();
        _locks.Dispose();
        if (_client.IsValueCreated)
        {
            _client.Value.Dispose();
        }
    }

    private static TMDbClient CreateClient()
    {
        var key = Plugin.Instance.Configuration.TmdbApiKey;
        return new TMDbClient(string.IsNullOrEmpty(key) ? TmdbUtils.ApiKey : key) { ThrowApiExceptions = false };
    }

    private static bool IsSilence(Exception ex, CancellationToken cancellationToken)
        => ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static string? GetPosterUrl(string? path) => string.IsNullOrEmpty(path) ? null : PosterAddress + path;

    private static (IReadOnlyList<CatalogMedia> Items, bool HasMore) ToPage(IEnumerable<CatalogMedia> items, int page, int pages)
        => (items.Where(i => i.PosterUrl is not null && i.Title.Length > 0).DistinctBy(i => i.ExternalId).ToList(), page < Math.Min(pages, LastPage));

    // An empty answer means that TMDB had a problem, so it is not kept
    private static SearchContainer<T> Require<T>(SearchContainer<T>? found)
        => found?.Results is null ? throw new HttpRequestException("There was no answer") : found;

    private async Task<T> KeepAsync<T>(string key, TimeSpan time, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(key, out T? known))
        {
            return known!;
        }

        // Many may open the page at once, and TMDB is asked only one time
        using var keyLock = await _locks.LockAsync(key, cancellationToken).ConfigureAwait(false);
        if (_cache.TryGetValue(key, out known))
        {
            return known!;
        }

        var value = await read().ConfigureAwait(false);
        _cache.Set(key, value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = time, Size = 1 });
        return value;
    }

    private async Task<IReadOnlyList<MediaGenreDto>> ReadGenresAsync(MediaRequestKind kind, string language, CancellationToken cancellationToken)
    {
        var genres = kind == MediaRequestKind.Movie
            ? await _client.Value.GetMovieGenresAsync(language, cancellationToken).ConfigureAwait(false)
            : await _client.Value.GetTvGenresAsync(language, cancellationToken).ConfigureAwait(false);
        if (genres is null)
        {
            throw new HttpRequestException("There was no answer");
        }

        return genres
            .Where(i => !string.IsNullOrEmpty(i.Name) && !_dailyGenres.Contains(i.Id))
            .Select(i => new MediaGenreDto(i.Id, i.Name!))
            .ToList();
    }

    private async Task<(IReadOnlyList<CatalogMedia> Items, bool HasMore)> ReadMoviesAsync(MediaDiscoverList list, int? genre, int page, string language, CancellationToken cancellationToken)
    {
        var today = DateTime.UtcNow.Date;
        var query = _client.Value.DiscoverMoviesAsync().IncludeAdultMovies(false).OrderBy(DiscoverMovieSortBy.PopularityDesc);
        query = list switch
        {
            // Out for watching at home, because what only runs in cinemas can't be had yet
            MediaDiscoverList.New => query
                .WithAnyOfReleaseTypes(ReleaseDateType.Digital, ReleaseDateType.Physical)
                .WhereReleaseDateIsAfter(today.AddDays(-NewDays))
                .WhereReleaseDateIsBefore(today)
                .WherePrimaryReleaseDateIsAfter(today.AddDays(-2 * 365)),
            MediaDiscoverList.ComingSoon => query
                .WherePrimaryReleaseDateIsAfter(today.AddDays(1))
                .WherePrimaryReleaseDateIsBefore(today.AddDays(SoonDays)),
            _ => query.WherePrimaryReleaseDateIsBefore(today).WhereVoteCountIsAtLeast(FewVotes)
        };
        if (genre is { } id)
        {
            query = query.IncludeWithAllOfGenre([id]);
        }

        var found = Require(await query.Query(language, page, cancellationToken).ConfigureAwait(false));
        return ToPage(found.Results!.Select(i => new CatalogMedia(i.Id, i.Id, i.Title ?? string.Empty, i.Overview, GetPosterUrl(i.PosterPath), i.ReleaseDate)), page, found.TotalPages);
    }

    private async Task<(IReadOnlyList<CatalogMedia> Items, bool HasMore)> ReadSeriesAsync(MediaDiscoverList list, int? genre, int page, string language, CancellationToken cancellationToken)
    {
        var today = DateTime.UtcNow.Date;
        var query = _client.Value.DiscoverTvShowsAsync().OrderBy(DiscoverTvShowSortBy.PopularityDesc).WhereGenresExclude(_dailyGenres);
        query = list switch
        {
            MediaDiscoverList.New => query.WhereFirstAirDateIsAfter(today.AddDays(-NewDays)).WhereFirstAirDateIsBefore(today),
            MediaDiscoverList.ComingSoon => query.WhereFirstAirDateIsAfter(today.AddDays(1)).WhereFirstAirDateIsBefore(today.AddDays(SoonDays)),
            _ => query.WhereFirstAirDateIsBefore(today).WhereVoteCountIsAtLeast(FewVotes)
        };
        if (genre is { } id)
        {
            query = query.WhereGenresInclude([id]);
        }

        var found = Require(await query.Query(language, page, cancellationToken).ConfigureAwait(false));
        var numbers = new int[found.Results!.Count];
        await Parallel.ForAsync(0, numbers.Length, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken }, async (place, token) =>
        {
            numbers[place] = await GetTvdbIdAsync(found.Results[place].Id, token).ConfigureAwait(false);
        }).ConfigureAwait(false);
        var items = found.Results
            .Select((i, place) => new CatalogMedia(numbers[place], i.Id, i.Name ?? string.Empty, i.Overview, GetPosterUrl(i.PosterPath), i.FirstAirDate))
            .Where(i => i.ExternalId > 0);
        return ToPage(items, page, found.TotalPages);
    }

    // Sonarr knows series by their number at TheTVDB
    private Task<int> GetTvdbIdAsync(int tmdbId, CancellationToken cancellationToken)
        => KeepAsync(
            FormattableString.Invariant($"tvdb {tmdbId}"),
            _keepNumbers,
            async () =>
            {
                var ids = await _client.Value.GetTvShowExternalIdsAsync(tmdbId, cancellationToken).ConfigureAwait(false);
                return int.TryParse(ids?.TvdbId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;
            },
            cancellationToken);
}
