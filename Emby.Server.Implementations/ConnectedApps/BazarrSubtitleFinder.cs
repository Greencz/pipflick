using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Subtitles;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Finds and downloads subtitles through Bazarr.
/// </summary>
public class BazarrSubtitleFinder : ISubtitleFinder
{
    /// <summary>
    /// Bazarr asks every website, which can take minutes.
    /// </summary>
    private static readonly TimeSpan _searchTimeout = TimeSpan.FromMinutes(4);

    private static readonly TimeSpan _downloadTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Bazarr forgets its results after a while, so they are not kept for long here either.
    /// </summary>
    private static readonly TimeSpan _keepResults = TimeSpan.FromMinutes(20);

    private readonly ConcurrentDictionary<Guid, Search> _searches = new();
    private readonly IConnectedApps _connectedApps;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly ISubtitleTimings _subtitleTimings;
    private readonly IFileSystem _fileSystem;
    private readonly NamingOptions _namingOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BazarrSubtitleFinder> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="BazarrSubtitleFinder"/> class.
    /// </summary>
    /// <param name="connectedApps">The connected apps.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="subtitleTimings">What people set for the old file.</param>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="namingOptions">The naming options.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger.</param>
    public BazarrSubtitleFinder(
        IConnectedApps connectedApps,
        IMediaSourceManager mediaSourceManager,
        ISubtitleTimings subtitleTimings,
        IFileSystem fileSystem,
        NamingOptions namingOptions,
        TimeProvider timeProvider,
        ILogger<BazarrSubtitleFinder> logger)
    {
        _connectedApps = connectedApps;
        _mediaSourceManager = mediaSourceManager;
        _subtitleTimings = subtitleTimings;
        _fileSystem = fileSystem;
        _namingOptions = namingOptions;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<SubtitleSearchDto> SearchAsync(Video video, bool isFresh, TimeSpan maxWait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(video);

        if (!_connectedApps.IsSet(ConnectedAppKind.Bazarr))
        {
            return Nothing(SubtitleSearchState.NotConnected);
        }

        var now = _timeProvider.GetUtcNow();
        foreach (var (id, old) in _searches)
        {
            if (now - old.Started > _keepResults)
            {
                _searches.TryRemove(id, out _);
            }
        }

        // Two people asking for the same film share one search
        var search = _searches.AddOrUpdate(
            video.Id,
            _ => new Search(now, new(() => RunSearchAsync(video))),
            (_, current) => isFresh && current.Work.Value.IsCompleted ? new Search(now, new(() => RunSearchAsync(video))) : current);

        try
        {
            var result = await search.Work.Value.WaitAsync(maxWait, cancellationToken).ConfigureAwait(false);
            return new SubtitleSearchDto(
                SubtitleSearchState.Done,
                result.Subtitles.Select(ToDto).ToList());
        }
        catch (TimeoutException)
        {
            return Nothing(SubtitleSearchState.Searching);
        }
        catch (SearchStoppedException ex)
        {
            _searches.TryRemove(new KeyValuePair<Guid, Search>(video.Id, search));
            return Nothing(ex.State);
        }
        catch (ConnectedAppException ex)
        {
            _searches.TryRemove(new KeyValuePair<Guid, Search>(video.Id, search));
            _logger.LogWarning(ex, "Bazarr could not search subtitles for {Path}", video.Path);
            return Nothing(SubtitleSearchState.Failed, ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<SubtitleDownloadDto> DownloadAsync(Video video, string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(video);

        if (!_searches.TryGetValue(video.Id, out var search)
            || !search.Work.Value.IsCompletedSuccessfully
            || (await search.Work.Value.ConfigureAwait(false)) is not { } result
            || result.Subtitles.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.Ordinal)) is not { } subtitle)
        {
            return new SubtitleDownloadDto(SubtitleDownloadState.Expired);
        }

        try
        {
            var before = GetSubtitleFiles(video);
            var lastJob = (await GetJobsAsync(cancellationToken).ConfigureAwait(false)).Select(i => i.Id).DefaultIfEmpty(0).Max();
            await _connectedApps.SendAsync<object>(
                ConnectedAppKind.Bazarr,
                HttpMethod.Post,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "/api/providers/{0}&hi={1}&forced={2}&original_format={3}&provider={4}&subtitle={5}",
                    result.Target,
                    IsTrue(subtitle.HearingImpaired),
                    IsTrue(subtitle.Forced),
                    IsTrue(subtitle.OriginalFormat),
                    Uri.EscapeDataString(subtitle.Provider ?? string.Empty),
                    Uri.EscapeDataString(id)),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            // Bazarr only says it has taken the job, so watch until the job ends
            var error = await WaitForJobAsync(lastJob, cancellationToken).ConfigureAwait(false);
            if (error is not null)
            {
                _logger.LogWarning("Bazarr could not download subtitles for {Path}: {Error}", video.Path, error);
                return new SubtitleDownloadDto(SubtitleDownloadState.Failed, Message: error);
            }

            var file = GetSubtitleFiles(video)
                .Where(i => !before.TryGetValue(i.Key, out var written) || written != i.Value)
                .OrderByDescending(i => i.Value)
                .Select(i => i.Key)
                .FirstOrDefault();
            if (file is null)
            {
                return new SubtitleDownloadDto(SubtitleDownloadState.NotVisible);
            }

            await _subtitleTimings.ForgetAsync(video.Id, file).ConfigureAwait(false);
            await video.RefreshMetadata(new MetadataRefreshOptions(new DirectoryService(_fileSystem)), cancellationToken).ConfigureAwait(false);
            var index = _mediaSourceManager.GetMediaStreams(video.Id)
                .FirstOrDefault(i => i.Type == MediaStreamType.Subtitle && string.Equals(i.Path, file, StringComparison.Ordinal))?.Index;
            return index is null
                ? new SubtitleDownloadDto(SubtitleDownloadState.NotVisible)
                : new SubtitleDownloadDto(SubtitleDownloadState.Done, index);
        }
        catch (ConnectedAppException ex)
        {
            _logger.LogWarning(ex, "Bazarr could not download subtitles for {Path}", video.Path);
            return new SubtitleDownloadDto(SubtitleDownloadState.Failed, Message: ex.Message);
        }
    }

    private static SubtitleSearchDto Nothing(SubtitleSearchState state, string? message = null) => new(state, [], message);

    private static bool IsTrue(string? value) => string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);

    private static FoundSubtitleDto ToDto(BazarrModels.Subtitle subtitle)
        => new(
            subtitle.Id!,
            subtitle.Language ?? string.Empty,
            string.Join(", ", (subtitle.ReleaseInfo ?? []).Select(i => i.ReplaceLineEndings(" ").Trim()).Distinct(StringComparer.OrdinalIgnoreCase)),
            subtitle.Provider ?? string.Empty,
            subtitle.Uploader,
            (int)Math.Clamp(Math.Round(subtitle.Score), 0, 100),
            IsTrue(subtitle.Forced),
            IsTrue(subtitle.HearingImpaired));

    /// <summary>
    /// The two apps can see the same folder under different names, so only the end of the path has to match.
    /// </summary>
    private static bool IsSameFile(string? theirs, string? ours)
        => !string.IsNullOrEmpty(theirs) && !string.IsNullOrEmpty(ours) && string.Equals(GetName(theirs), GetName(ours), StringComparison.OrdinalIgnoreCase);

    private static string GetName(string path) => path.TrimEnd('/', '\\')[(path.TrimEnd('/', '\\').LastIndexOfAny(['/', '\\']) + 1)..];

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private async Task<Found> RunSearchAsync(Video video)
    {
        var target = video is Episode episode
            ? await FindEpisodeAsync(episode).ConfigureAwait(false)
            : await FindMovieAsync(video).ConfigureAwait(false);

        var answer = await AskAsync<BazarrModels.Envelope<BazarrModels.Subtitle>>("/api/providers/" + target.Search, _searchTimeout).ConfigureAwait(false);
        return new Found(target.Download, (answer?.Data ?? []).Where(i => !string.IsNullOrEmpty(i.Id)).ToList());
    }

    private async Task<Target> FindMovieAsync(Video video)
    {
        var movies = (await AskAsync<BazarrModels.Envelope<BazarrModels.Movie>>("/api/movies?start=0&length=-1").ConfigureAwait(false))?.Data ?? [];
        var imdbId = video.GetProviderId(MetadataProvider.Imdb);
        var movie = movies.Find(i => IsSameFile(i.Path, video.Path))
            ?? movies.Find(i => !string.IsNullOrEmpty(imdbId) && string.Equals(i.ImdbId, imdbId, StringComparison.OrdinalIgnoreCase))
            ?? throw new SearchStoppedException(SubtitleSearchState.NotKnown);

        await EnsureLanguagesAsync(movie.ProfileId, movies.Select(i => i.ProfileId), "/api/movies?radarrid=" + Text(movie.RadarrId)).ConfigureAwait(false);
        var target = "movies?radarrid=" + Text(movie.RadarrId);
        return new Target(target, target);
    }

    private async Task<Target> FindEpisodeAsync(Episode episode)
    {
        var all = (await AskAsync<BazarrModels.Envelope<BazarrModels.Series>>("/api/series?start=0&length=-1").ConfigureAwait(false))?.Data ?? [];
        var imdbId = episode.Series?.GetProviderId(MetadataProvider.Imdb);
        var series = all.Find(i => IsSameFile(i.Path, episode.Series?.Path))
            ?? all.Find(i => !string.IsNullOrEmpty(imdbId) && string.Equals(i.ImdbId, imdbId, StringComparison.OrdinalIgnoreCase))
            ?? throw new SearchStoppedException(SubtitleSearchState.NotKnown);

        var episodes = (await AskAsync<BazarrModels.Envelope<BazarrModels.Episode>>("/api/episodes?seriesid[]=" + Text(series.SonarrSeriesId)).ConfigureAwait(false))?.Data ?? [];
        var found = episodes.Find(i => IsSameFile(i.Path, episode.Path))
            ?? episodes.Find(i => i.Season == episode.ParentIndexNumber && i.Number == episode.IndexNumber)
            ?? throw new SearchStoppedException(SubtitleSearchState.NotKnown);

        await EnsureLanguagesAsync(series.ProfileId, all.Select(i => i.ProfileId), "/api/series?seriesid=" + Text(series.SonarrSeriesId)).ConfigureAwait(false);
        return new Target(
            "episodes?episodeid=" + Text(found.SonarrEpisodeId),
            "episodes?seriesid=" + Text(series.SonarrSeriesId) + "&episodeid=" + Text(found.SonarrEpisodeId));
    }

    /// <summary>
    /// Bazarr finds nothing for a film without a language profile, so give it the chosen one, or the one most others have.
    /// </summary>
    private async Task EnsureLanguagesAsync(int? current, IEnumerable<int?> others, string path)
    {
        if (current is not null)
        {
            return;
        }

        var chosen = _connectedApps.Options.Bazarr.LanguageProfileId;
        var profile = (chosen is null ? null : (await GetProfilesAsync().ConfigureAwait(false)).Find(i => i.ProfileId == chosen)?.ProfileId)
            ?? others.Where(i => i is not null).GroupBy(i => i!.Value).OrderByDescending(i => i.Count()).Select(i => (int?)i.Key).FirstOrDefault()
            ?? (await GetProfilesAsync().ConfigureAwait(false)).FirstOrDefault()?.ProfileId
            ?? throw new SearchStoppedException(SubtitleSearchState.NoLanguages);

        await _connectedApps.SendAsync<object>(ConnectedAppKind.Bazarr, HttpMethod.Post, path + "&profileid=" + Text(profile)).ConfigureAwait(false);
    }

    private async Task<List<BazarrModels.Profile>> GetProfilesAsync()
        => await AskAsync<List<BazarrModels.Profile>>("/api/system/languages/profiles").ConfigureAwait(false) ?? [];

    private async Task<string?> WaitForJobAsync(int lastJob, CancellationToken cancellationToken)
    {
        var end = _timeProvider.GetUtcNow() + _downloadTimeout;
        while (_timeProvider.GetUtcNow() < end)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), _timeProvider, cancellationToken).ConfigureAwait(false);
            var job = (await GetJobsAsync(cancellationToken).ConfigureAwait(false))
                .Where(i => i.Id > lastJob && i.Name?.Contains("manual", StringComparison.OrdinalIgnoreCase) == true)
                .MinBy(i => i.Id);
            switch (job?.Status)
            {
                case "completed":
                    return null;
                case "failed" or "canceled":
                    // "Failed to manually download Subtitles for Film (1963): the reason"
                    var name = job.Name!;
                    var reason = name.LastIndexOf("): ", StringComparison.Ordinal);
                    return reason < 0 ? name : name[(reason + 3)..];
            }
        }

        return "No answer";
    }

    private async Task<List<BazarrModels.Job>> GetJobsAsync(CancellationToken cancellationToken)
        => (await _connectedApps.SendAsync<BazarrModels.Envelope<BazarrModels.Job>>(
            ConnectedAppKind.Bazarr,
            HttpMethod.Get,
            "/api/system/jobs",
            cancellationToken: cancellationToken).ConfigureAwait(false))?.Data ?? [];

    private Task<T?> AskAsync<T>(string path, TimeSpan? timeout = null)
        => _connectedApps.SendAsync<T>(ConnectedAppKind.Bazarr, HttpMethod.Get, path, timeout: timeout);

    private Dictionary<string, DateTime> GetSubtitleFiles(Video video)
    {
        var folder = new DirectoryInfo(video.ContainingFolderPath);
        return !folder.Exists
            ? []
            : folder.EnumerateFiles()
                .Where(i => _namingOptions.SubtitleFileExtensions.Contains(i.Extension, StringComparer.OrdinalIgnoreCase))
                .ToDictionary(i => i.FullName, i => i.LastWriteTimeUtc, StringComparer.Ordinal);
    }

    private sealed record Target(string Search, string Download);

    private sealed record Found(string Target, List<BazarrModels.Subtitle> Subtitles);

    private sealed record Search(DateTimeOffset Started, Lazy<Task<Found>> Work);

    private sealed class SearchStoppedException(SubtitleSearchState state) : Exception
    {
        public SubtitleSearchState State { get; } = state;
    }
}
