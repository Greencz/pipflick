using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Subtitles;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Finds and downloads subtitles through Bazarr.
/// </summary>
public class BazarrSubtitleFinder : ISubtitleFinder
{
    private const string AllMovies = "/api/movies?start=0&length=-1";

    /// <summary>
    /// What Bazarr adds to the names on the one website it knows it of. There is a field for it here.
    /// </summary>
    private const string MachineMark = "[machine translated]";

    /// <summary>
    /// The website that has them in most languages. A setting of Bazarr decides whether they are found.
    /// </summary>
    private const string MachineSource = "subtitlecat";

    private const string SettingsPath = "/api/system/settings";

    private const string AllSeries = "/api/series?start=0&length=-1";

    /// <summary>
    /// Bazarr asks every website, which can take minutes.
    /// </summary>
    private static readonly TimeSpan _searchTimeout = TimeSpan.FromMinutes(4);

    private static readonly TimeSpan _downloadTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Bazarr forgets its results after a while, so they are not kept for long here either.
    /// </summary>
    private static readonly TimeSpan _keepResults = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Websites that need no account, for a Bazarr nobody has set up yet.
    /// </summary>
    private static readonly string[] _freeSources = ["yifysubtitles", "tvsubtitles", MachineSource, "subf2m", "supersubtitles"];

    private static readonly string[] _machineWords = ["machine translat", "machine-translat", "ai translat", "ai-translat", "auto translat", "auto-translat", "google translat"];

    /// <summary>
    /// One search for each film and language, the language is empty for those Bazarr looks for anyway.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid VideoId, string Language), Search> _searches = new();
    private readonly IConnectedApps _connectedApps;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly ISubtitleTimings _subtitleTimings;
    private readonly IFileSystem _fileSystem;
    private readonly NamingOptions _namingOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BazarrSubtitleFinder> _logger;
    private readonly BazarrLanguages _languages;

    /// <summary>
    /// Initializes a new instance of the <see cref="BazarrSubtitleFinder"/> class.
    /// </summary>
    /// <param name="connectedApps">The connected apps.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="subtitleTimings">What people set for the old file.</param>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="namingOptions">The naming options.</param>
    /// <param name="localization">Knows the codes of languages.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger.</param>
    public BazarrSubtitleFinder(
        IConnectedApps connectedApps,
        IMediaSourceManager mediaSourceManager,
        ISubtitleTimings subtitleTimings,
        IFileSystem fileSystem,
        NamingOptions namingOptions,
        ILocalizationManager localization,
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
        _languages = new BazarrLanguages(connectedApps, localization, timeProvider);
    }

    /// <inheritdoc />
    public async Task<SubtitleLanguagesDto> GetLanguagesAsync(string? readerLanguage, CancellationToken cancellationToken)
    {
        if (!_connectedApps.IsSet(ConnectedAppKind.Bazarr))
        {
            return new SubtitleLanguagesDto(SubtitleSearchState.NotConnected, []);
        }

        try
        {
            var languages = await _languages.GetAllAsync(readerLanguage, cancellationToken).ConfigureAwait(false);
            return new SubtitleLanguagesDto(languages.Count > 0 ? SubtitleSearchState.Done : SubtitleSearchState.Failed, languages);
        }
        catch (ConnectedAppException ex)
        {
            _logger.LogWarning(ex, "Bazarr did not say which languages it knows");
            return new SubtitleLanguagesDto(SubtitleSearchState.Failed, []);
        }
    }

    /// <inheritdoc />
    public async Task<SubtitleSetupDto> GetSetupAsync(CancellationToken cancellationToken)
    {
        var (sources, isMachineTranslated) = await ReadSourcesAsync(cancellationToken).ConfigureAwait(false);
        var chosen = _connectedApps.Options.Bazarr.LanguageProfileId;
        var profile = chosen is null ? null : (await GetProfilesAsync().ConfigureAwait(false)).Find(i => i.ProfileId == chosen);
        var languages = (profile?.Items ?? []).Select(i => i.Language).OfType<string>().Distinct(StringComparer.Ordinal).Select(BazarrLanguages.ToTag).ToList();
        return new SubtitleSetupDto(languages, sources.Count > 0, isMachineTranslated && sources.Contains(MachineSource));
    }

    /// <inheritdoc />
    public async Task<bool> SaveSetupAsync(IReadOnlyCollection<string> languages, bool isMachineTranslated, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(languages);

        List<string> codes = [];
        foreach (var language in languages)
        {
            if (await _languages.FindCodeAsync(language, cancellationToken).ConfigureAwait(false) is { } code)
            {
                codes.Add(code);
            }
        }

        if (codes.Count == 0)
        {
            return false;
        }

        var (sources, wasMachineTranslated) = await ReadSourcesAsync(cancellationToken).ConfigureAwait(false);
        var wanted = sources.Count == 0 ? _freeSources : isMachineTranslated ? sources.Union([MachineSource]).ToArray() : sources;
        List<KeyValuePair<string, string>> fields = [];
        if (wanted.Count != sources.Count)
        {
            // It takes the place of the whole list, so it always has to be complete
            fields.AddRange(wanted.Select(i => new KeyValuePair<string, string>("settings-general-enabled_providers", i)));
        }

        if (isMachineTranslated != wasMachineTranslated)
        {
            fields.Add(new("settings-subtitlecat-include_machine_translated", isMachineTranslated ? "true" : "false"));
        }

        if (fields.Count > 0)
        {
            await _connectedApps.SendAsync<object>(ConnectedAppKind.Bazarr, HttpMethod.Post, SettingsPath, new ConnectedAppForm(fields), _downloadTimeout, cancellationToken).ConfigureAwait(false);
        }

        var saved = _connectedApps.Options;
        var id = await _languages.EnsureAsync(saved.Bazarr.LanguageProfileId, codes).ConfigureAwait(false);
        if (id != saved.Bazarr.LanguageProfileId)
        {
            _connectedApps.Save(new ConnectedAppsOptions
            {
                Radarr = saved.Radarr,
                Sonarr = saved.Sonarr,
                Bazarr = new ConnectedAppOptions { Url = saved.Bazarr.Url, ApiKey = saved.Bazarr.ApiKey, LanguageProfileId = id },
                SetupStep = saved.SetupStep
            });
        }

        return true;
    }

    /// <inheritdoc />
    public async Task<bool> AddLanguagesAsync(MediaRequestKind kind, int externalId, IReadOnlyCollection<string> languages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(languages);

        var isMovie = kind == MediaRequestKind.Movie;
        var app = isMovie ? ConnectedAppKind.Radarr : ConnectedAppKind.Sonarr;
        if (!_connectedApps.IsSet(ConnectedAppKind.Bazarr) || !_connectedApps.IsSet(app))
        {
            return false;
        }

        try
        {
            var codes = new List<string>();
            foreach (var language in languages)
            {
                if (await _languages.FindCodeAsync(language, cancellationToken).ConfigureAwait(false) is { } code)
                {
                    codes.Add(code);
                }
            }

            // Bazarr has the same numbers as Radarr and Sonarr, and does not tell the one of TMDB
            var path = isMovie ? "/api/v3/movie?tmdbId=" : "/api/v3/series?tvdbId=";
            var source = (await _connectedApps.SendAsync<List<BazarrModels.Source>>(app, HttpMethod.Get, path + Text(externalId), cancellationToken: cancellationToken).ConfigureAwait(false))?.FirstOrDefault();
            if (codes.Count == 0 || source is null)
            {
                return false;
            }

            var title = isMovie ? Title.Movie(source.Id) : Title.Series(source.Id);
            if (!await IsKnownAsync(title).ConfigureAwait(false))
            {
                // It has just arrived
                await PatchAsync(title, "sync", cancellationToken).ConfigureAwait(false);
                if (!await IsKnownAsync(title).ConfigureAwait(false))
                {
                    return false;
                }
            }

            await _languages.WidenAsync(title.Read, title.Write, () => FindDefaultProfileAsync(isMovie), codes).ConfigureAwait(false);
            await PatchAsync(title, "search-missing", cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ConnectedAppException ex)
        {
            _logger.LogWarning(ex, "Bazarr could not be told which subtitles to look for ({Kind} {ExternalId})", kind, externalId);
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<SubtitleSearchDto> SearchAsync(Video video, string? language, bool isFresh, TimeSpan maxWait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(video);

        if (!_connectedApps.IsSet(ConnectedAppKind.Bazarr))
        {
            return Nothing(SubtitleSearchState.NotConnected);
        }

        string? code = null;
        if (!string.IsNullOrWhiteSpace(language))
        {
            try
            {
                code = await _languages.FindCodeAsync(language, cancellationToken).ConfigureAwait(false);
            }
            catch (ConnectedAppException ex)
            {
                _logger.LogWarning(ex, "Bazarr did not say which languages it knows");
                return Nothing(SubtitleSearchState.Failed, ex.Message);
            }

            if (code is null)
            {
                return Nothing(SubtitleSearchState.UnknownLanguage);
            }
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
        var key = (video.Id, code ?? string.Empty);
        var search = _searches.AddOrUpdate(
            key,
            _ => new Search(now, new(() => RunSearchAsync(video, code))),
            (_, current) => isFresh && current.Work.Value.IsCompleted ? new Search(now, new(() => RunSearchAsync(video, code))) : current);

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
            _searches.TryRemove(new KeyValuePair<(Guid, string), Search>(key, search));
            return Nothing(ex.State);
        }
        catch (ConnectedAppException ex)
        {
            _searches.TryRemove(new KeyValuePair<(Guid, string), Search>(key, search));
            _logger.LogWarning(ex, "Bazarr could not search subtitles for {Path}", video.Path);
            return Nothing(SubtitleSearchState.Failed, ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<SubtitleDownloadDto> DownloadAsync(Video video, string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(video);

        BazarrModels.Subtitle? subtitle = null;
        var target = string.Empty;
        foreach (var (_, search) in _searches.Where(i => i.Key.VideoId == video.Id && i.Value.Work.Value.IsCompletedSuccessfully))
        {
            var result = await search.Work.Value.ConfigureAwait(false);
            if (result.Subtitles.Find(i => string.Equals(i.Id, id, StringComparison.Ordinal)) is { } found)
            {
                (subtitle, target) = (found, result.Target);
                break;
            }
        }

        if (subtitle is null)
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
                    target,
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
            BazarrLanguages.ToTag(subtitle.Language),
            string.Join(", ", (subtitle.ReleaseInfo ?? []).Select(i => i.Replace(MachineMark, string.Empty, StringComparison.OrdinalIgnoreCase).ReplaceLineEndings(" ").Trim()).Distinct(StringComparer.OrdinalIgnoreCase)),
            subtitle.Provider ?? string.Empty,
            subtitle.Uploader,
            (int)Math.Clamp(Math.Round(subtitle.Score), 0, 100),
            IsTrue(subtitle.Forced),
            IsTrue(subtitle.HearingImpaired),
            IsMachineTranslated(subtitle));

    /// <summary>
    /// Bazarr has no field for it, the websites that know it write it into the name.
    /// </summary>
    private static bool IsMachineTranslated(BazarrModels.Subtitle subtitle)
        => (subtitle.ReleaseInfo ?? []).Exists(i => _machineWords.Any(word => i.Contains(word, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The two apps can see the same folder under different names, so only the end of the path has to match.
    /// </summary>
    private static bool IsSameFile(string? theirs, string? ours)
        => !string.IsNullOrEmpty(theirs) && !string.IsNullOrEmpty(ours) && string.Equals(GetName(theirs), GetName(ours), StringComparison.OrdinalIgnoreCase);

    private static string GetName(string path) => path.TrimEnd('/', '\\')[(path.TrimEnd('/', '\\').LastIndexOfAny(['/', '\\']) + 1)..];

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private async Task<Found> RunSearchAsync(Video video, string? code)
    {
        var target = video is Episode episode
            ? await FindEpisodeAsync(episode, code).ConfigureAwait(false)
            : await FindMovieAsync(video, code).ConfigureAwait(false);

        var answer = await AskAsync<BazarrModels.Envelope<BazarrModels.Subtitle>>("/api/providers/" + target.Search, _searchTimeout).ConfigureAwait(false);
        return new Found(
            target.Download,
            (answer?.Data ?? []).Where(i => !string.IsNullOrEmpty(i.Id) && (code is null || BazarrLanguages.IsIn(i.Language, code))).ToList());
    }

    private async Task<Target> FindMovieAsync(Video video, string? code)
    {
        var movies = (await AskAsync<BazarrModels.Envelope<BazarrModels.Movie>>(AllMovies).ConfigureAwait(false))?.Data ?? [];
        var imdbId = video.GetProviderId(MetadataProvider.Imdb);
        var movie = movies.Find(i => IsSameFile(i.Path, video.Path))
            ?? movies.Find(i => !string.IsNullOrEmpty(imdbId) && string.Equals(i.ImdbId, imdbId, StringComparison.OrdinalIgnoreCase))
            ?? throw new SearchStoppedException(SubtitleSearchState.NotKnown);

        await EnsureLanguagesAsync(Title.Movie(movie.RadarrId), movie.ProfileId, movies.Select(i => i.ProfileId), code).ConfigureAwait(false);
        var target = "movies?radarrid=" + Text(movie.RadarrId);
        return new Target(target, target);
    }

    private async Task<Target> FindEpisodeAsync(Episode episode, string? code)
    {
        var all = (await AskAsync<BazarrModels.Envelope<BazarrModels.Series>>(AllSeries).ConfigureAwait(false))?.Data ?? [];
        var imdbId = episode.Series?.GetProviderId(MetadataProvider.Imdb);
        var series = all.Find(i => IsSameFile(i.Path, episode.Series?.Path))
            ?? all.Find(i => !string.IsNullOrEmpty(imdbId) && string.Equals(i.ImdbId, imdbId, StringComparison.OrdinalIgnoreCase))
            ?? throw new SearchStoppedException(SubtitleSearchState.NotKnown);

        var episodes = (await AskAsync<BazarrModels.Envelope<BazarrModels.Episode>>("/api/episodes?seriesid[]=" + Text(series.SonarrSeriesId)).ConfigureAwait(false))?.Data ?? [];
        var found = episodes.Find(i => IsSameFile(i.Path, episode.Path))
            ?? episodes.Find(i => i.Season == episode.ParentIndexNumber && i.Number == episode.IndexNumber)
            ?? throw new SearchStoppedException(SubtitleSearchState.NotKnown);

        await EnsureLanguagesAsync(Title.Series(series.SonarrSeriesId), series.ProfileId, all.Select(i => i.ProfileId), code).ConfigureAwait(false);
        return new Target(
            "episodes?episodeid=" + Text(found.SonarrEpisodeId),
            "episodes?seriesid=" + Text(series.SonarrSeriesId) + "&episodeid=" + Text(found.SonarrEpisodeId));
    }

    /// <summary>
    /// Bazarr only searches the languages of the title's profile, and finds nothing for a film without one.
    /// </summary>
    private async Task EnsureLanguagesAsync(Title title, int? current, IEnumerable<int?> others, string? code)
    {
        if (code is not null)
        {
            await _languages.WidenAsync(title.Read, title.Write, () => FindDefaultProfileAsync(others), [code]).ConfigureAwait(false);
        }
        else if (current is null)
        {
            var profile = await FindDefaultProfileAsync(others).ConfigureAwait(false) ?? throw new SearchStoppedException(SubtitleSearchState.NoLanguages);
            await _connectedApps.SendAsync<object>(ConnectedAppKind.Bazarr, HttpMethod.Post, title.Write + "&profileid=" + Text(profile)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The chosen profile, or the one most others have.
    /// </summary>
    private async Task<int?> FindDefaultProfileAsync(IEnumerable<int?> others)
    {
        var chosen = _connectedApps.Options.Bazarr.LanguageProfileId;
        return (chosen is null ? null : (await GetProfilesAsync().ConfigureAwait(false)).Find(i => i.ProfileId == chosen)?.ProfileId)
            ?? others.Where(i => i is not null).GroupBy(i => i!.Value).OrderByDescending(i => i.Count()).Select(i => (int?)i.Key).FirstOrDefault()
            ?? (await GetProfilesAsync().ConfigureAwait(false)).FirstOrDefault()?.ProfileId;
    }

    private async Task<int?> FindDefaultProfileAsync(bool isMovie)
        => await FindDefaultProfileAsync(
            ((await AskAsync<BazarrModels.Envelope<BazarrModels.Title>>(isMovie ? AllMovies : AllSeries).ConfigureAwait(false))?.Data ?? []).Select(i => i.ProfileId)).ConfigureAwait(false);

    private async Task<bool> IsKnownAsync(Title title)
        => (await AskAsync<BazarrModels.Envelope<BazarrModels.Title>>(title.Read).ConfigureAwait(false))?.Data?.Count > 0;

    private Task PatchAsync(Title title, string action, CancellationToken cancellationToken)
        => _connectedApps.SendAsync<object>(
            ConnectedAppKind.Bazarr,
            HttpMethod.Patch,
            title.Write + "&action=" + action,
            timeout: _downloadTimeout,
            cancellationToken: cancellationToken);

    /// <summary>
    /// All settings come at once, passwords too. Only these two are read, and nothing is kept.
    /// </summary>
    private async Task<(IReadOnlyList<string> Sources, bool IsMachineTranslated)> ReadSourcesAsync(CancellationToken cancellationToken)
    {
        var settings = await _connectedApps.SendAsync<JsonObject>(ConnectedAppKind.Bazarr, HttpMethod.Get, SettingsPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (settings?["general"]?["enabled_providers"] is not JsonArray enabled)
        {
            // Saving a list that was not understood would turn websites off
            throw new ConnectedAppException(ConnectedAppState.WrongApp, "The settings make no sense");
        }

        return (enabled.Select(i => i?.ToString()).OfType<string>().ToList(), settings[MachineSource]?["include_machine_translated"]?.ToString() is "true" or "True");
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

    /// <summary>
    /// Where a film or series is in Bazarr.
    /// </summary>
    private sealed record Title(string Read, string Write)
    {
        public static Title Movie(int id) => new("/api/movies?radarrid[]=" + Text(id), "/api/movies?radarrid=" + Text(id));

        public static Title Series(int id) => new("/api/series?seriesid[]=" + Text(id), "/api/series?seriesid=" + Text(id));
    }

    private sealed record Target(string Search, string Download);

    private sealed record Found(string Target, List<BazarrModels.Subtitle> Subtitles);

    private sealed record Search(DateTimeOffset Started, Lazy<Task<Found>> Work);

    private sealed class SearchStoppedException(SubtitleSearchState state) : Exception
    {
        public SubtitleSearchState State { get; } = state;
    }
}
