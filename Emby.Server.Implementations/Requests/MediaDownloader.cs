using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Speaks with Radarr about films and with Sonarr about series.
/// </summary>
internal sealed class MediaDownloader : IDisposable
{
    private const int ResultsPerKind = 12;
    private static readonly TimeSpan _shortTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _searchTimeout = TimeSpan.FromSeconds(12);

    // Every search site is asked, and the slowest one decides
    private static readonly TimeSpan _copiesTimeout = TimeSpan.FromSeconds(100);
    private static readonly TimeSpan _maxAge = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan _settleTime = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan _lookEvery = TimeSpan.FromMilliseconds(400);

    private readonly IConnectedApps _apps;
    private readonly DownloadPace _pace;
    private readonly ConcurrentDictionary<MediaRequestKind, (DateTime Date, Task<Activity> Activity)> _activity = new();

    public MediaDownloader(IConnectedApps apps, TimeProvider timeProvider)
    {
        _apps = apps;
        _pace = new DownloadPace(timeProvider);
        Qualities = new MediaQualities(apps);
    }

    public MediaQualities Qualities { get; }

    public static ConnectedAppKind AppFor(MediaRequestKind kind) => kind == MediaRequestKind.Movie ? ConnectedAppKind.Radarr : ConnectedAppKind.Sonarr;

    public bool IsSet(MediaRequestKind kind) => _apps.IsSet(AppFor(kind));

    public void Forget() => _activity.Clear();

    public void Dispose() => Qualities.Dispose();

    public async Task<IReadOnlyList<FoundMedia>> SearchAsync(MediaRequestKind kind, string term, CancellationToken cancellationToken)
    {
        var path = (kind == MediaRequestKind.Movie ? "/api/v3/movie/lookup?term=" : "/api/v3/series/lookup?term=") + Uri.EscapeDataString(term);
        var found = await _apps.SendAsync<JsonArray>(AppFor(kind), HttpMethod.Get, path, null, _searchTimeout, cancellationToken).ConfigureAwait(false);
        return (found ?? []).OfType<JsonObject>().Select(i => FoundMedia.Read(kind, i)).OfType<FoundMedia>().Take(ResultsPerKind).ToList();
    }

    public async Task<FoundMedia?> FindAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
        => await LookUpAsync(kind, externalId, cancellationToken).ConfigureAwait(false) is { } json ? FoundMedia.Read(kind, json) : null;

    // Gets a film or series the app already has.
    public async Task<KnownMedia?> GetKnownAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
    {
        var app = AppFor(kind);
        var path = kind == MediaRequestKind.Movie ? Invariant($"/api/v3/movie?tmdbId={externalId}") : Invariant($"/api/v3/series?tvdbId={externalId}");
        var found = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, path, null, _shortTimeout, cancellationToken).ConfigureAwait(false);
        if (found?.OfType<JsonObject>().FirstOrDefault(i => ReadInt(i["id"]) > 0) is not { } json)
        {
            return null;
        }

        if (kind == MediaRequestKind.Movie)
        {
            return new KnownMedia(json, []);
        }

        var episodes = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, Invariant($"/api/v3/episode?seriesId={ReadInt(json["id"])}"), null, _searchTimeout, cancellationToken).ConfigureAwait(false);
        return new KnownMedia(json, (episodes ?? []).OfType<JsonObject>().Select(i => new KnownEpisode(
            ReadInt(i["seasonNumber"]),
            ReadInt(i["episodeNumber"]),
            MediaStatus.ReadDate(i["airDateUtc"]),
            ReadBool(i["hasFile"]))).ToList());
    }

    // Has it looked for and downloaded, also when the app knows it but was told not to care about it.
    public async Task<MediaChange> GetAsync(MediaRequestKind kind, int externalId, IReadOnlyList<int>? seasons, bool wantsNewEpisodes, MediaQuality? quality, bool replacesFile, bool isChange, CancellationToken cancellationToken)
    {
        _activity.TryRemove(kind, out _);
        if (await GetKnownAsync(kind, externalId, cancellationToken).ConfigureAwait(false) is { } known)
        {
            return await TurnOnAsync(kind, known, seasons, wantsNewEpisodes, quality, replacesFile, isChange, cancellationToken).ConfigureAwait(false);
        }

        var app = AppFor(kind);
        var isMovie = kind == MediaRequestKind.Movie;
        var json = await LookUpAsync(kind, externalId, cancellationToken).ConfigureAwait(false)
            ?? throw new ConnectedAppException(ConnectedAppState.Error, app + " no longer knows this title");
        var options = _apps.Options.Get(app);
        json["qualityProfileId"] = quality is { } wanted
            ? (await Qualities.EnsureAsync(app, wanted, replacesFile, cancellationToken).ConfigureAwait(false)).Id
            : options.QualityProfileId ?? await GetFirstAsync(app, "/api/v3/qualityprofile", i => ReadInt(i["id"]), "quality profile", cancellationToken).ConfigureAwait(false);
        json["rootFolderPath"] = string.IsNullOrEmpty(options.RootFolder)
            ? await GetFirstAsync(app, "/api/v3/rootfolder", i => i["path"]!.ToString(), "folder", cancellationToken).ConfigureAwait(false)
            : options.RootFolder;
        json["monitored"] = true;
        List<int> added = [];
        if (isMovie)
        {
            json["minimumAvailability"] = "released";
            json["addOptions"] = new JsonObject { ["searchForMovie"] = true };
        }
        else
        {
            foreach (var season in KnownMedia.GetSeasons(json))
            {
                var number = ReadInt(season["seasonNumber"]);
                var isWanted = seasons is null || seasons.Contains(number);
                season["monitored"] = isWanted;
                if (isWanted)
                {
                    added.Add(number);
                }
            }

            json["seasonFolder"] = true;
            json["monitorNewItems"] = wantsNewEpisodes ? "all" : "none";

            // Without "monitor" Sonarr takes the seasons as they are marked above
            json["addOptions"] = new JsonObject { ["ignoreEpisodesWithFiles"] = true, ["searchForMissingEpisodes"] = true };
        }

        var created = await _apps.SendAsync<JsonObject>(app, HttpMethod.Post, isMovie ? "/api/v3/movie" : "/api/v3/series", json, null, cancellationToken).ConfigureAwait(false);
        return new MediaChange(ReadInt(created?["id"]), true, true, wantsNewEpisodes, added);
    }

    /// <summary>
    /// Undoes what was changed to get something, as far as nobody else wants it.
    /// </summary>
    /// <param name="ours">What was changed.</param>
    /// <param name="isStillWanted">Whether anybody else wants the title.</param>
    /// <param name="seasonsStillWanted">The seasons others want, or null for all of them.</param>
    /// <param name="areNewStillWanted">Whether others want new episodes.</param>
    /// <param name="deleteFiles">Whether an administrator wants the files gone too.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task StopAsync(MediaDownload ours, bool isStillWanted, IReadOnlyList<int>? seasonsStillWanted, bool areNewStillWanted, bool deleteFiles, CancellationToken cancellationToken)
    {
        if (isStillWanted && (ours.Kind == MediaRequestKind.Movie || seasonsStillWanted is null))
        {
            return;
        }

        var app = AppFor(ours.Kind);
        var isMovie = ours.Kind == MediaRequestKind.Movie;
        var known = await GetKnownAsync(ours.Kind, ours.ExternalId, cancellationToken).ConfigureAwait(false);
        if (known is null || known.AppId != ours.AppId)
        {
            // Somebody took it out, or put it back themselves. Either way it's not ours any more
            return;
        }

        // Before anything is changed, so that nothing is half done when the app does not get ready
        await SettleAsync(ours.Kind, known.AppId, ours.DateSearched, cancellationToken).ConfigureAwait(false);
        known = await GetKnownAsync(ours.Kind, ours.ExternalId, cancellationToken).ConfigureAwait(false) ?? known;
        _activity.TryRemove(ours.Kind, out _);
        var path = Invariant($"/api/v3/{(isMovie ? "movie" : "series")}/{known.AppId}");
        var turnedOn = SeasonNumbers.Parse(ours.SeasonsTurnedOn) ?? [];
        var dropped = turnedOn.Where(i => !isStillWanted || !seasonsStillWanted!.Contains(i)).ToList();

        // Seasons somebody turned on in Sonarr itself are wanted by them
        var isOnlyOurs = ours.WasAdded && !isStillWanted && !known.WatchedSeasons.Except(turnedOn).Any();
        var downloads = (await GetQueueAsync(ours.Kind, _shortTimeout, cancellationToken).ConfigureAwait(false))
            .Where(i => ReadInt(i[isMovie ? "movieId" : "seriesId"]) == known.AppId)
            .GroupBy(i => i["downloadId"]?.ToString() ?? i["id"]!.ToString())
            .Where(i => isOnlyOurs || (isMovie ? ours.WasTurnedOn : i.All(part => dropped.Contains(ReadInt(part["seasonNumber"])))))
            .SelectMany(i => i)
            .Select(i => JsonValue.Create(ReadInt(i["id"])))
            .ToArray<JsonNode>();

        if (!isOnlyOurs)
        {
            foreach (var season in KnownMedia.GetSeasons(known.Json).Where(i => dropped.Contains(ReadInt(i["seasonNumber"]))))
            {
                season["monitored"] = false;
            }

            if (ours.WereNewSeasonsTurnedOn && !areNewStillWanted)
            {
                known.Json["monitorNewItems"] = "none";
            }

            if (ours.WasTurnedOn && !isStillWanted && known.WatchedSeasons.Count == 0)
            {
                known.Json["monitored"] = false;
                var before = SeasonNumbers.Parse(ours.SeasonsMarkedBefore) ?? [];
                foreach (var season in KnownMedia.GetSeasons(known.Json))
                {
                    season["monitored"] = before.Contains(ReadInt(season["seasonNumber"]));
                }
            }

            await _apps.SendAsync<JsonNode>(app, HttpMethod.Put, path, known.Json, null, cancellationToken).ConfigureAwait(false);
        }

        if (downloads.Length > 0)
        {
            await _apps.SendAsync<JsonNode>(app, HttpMethod.Delete, "/api/v3/queue/bulk?removeFromClient=true&blocklist=false&skipRedownload=true", new JsonObject { ["ids"] = new JsonArray(downloads) }, null, cancellationToken).ConfigureAwait(false);
        }

        if (isOnlyOurs)
        {
            await _apps.SendAsync<JsonNode>(app, HttpMethod.Delete, Invariant($"{path}?deleteFiles={(deleteFiles ? "true" : "false")}"), null, null, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stops looking for a better copy of a film that is here. The film itself stays as it is, also in Radarr.
    /// </summary>
    /// <param name="ours">What was changed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether there is a film to keep.</returns>
    public async Task<bool> StopReplacingAsync(MediaDownload ours, CancellationToken cancellationToken)
    {
        if (await GetKnownAsync(ours.Kind, ours.ExternalId, cancellationToken).ConfigureAwait(false) is not { HasFile: true } known)
        {
            return false;
        }

        await SettleAsync(ours.Kind, known.AppId, ours.DateSearched, cancellationToken).ConfigureAwait(false);
        known = await GetKnownAsync(ours.Kind, ours.ExternalId, cancellationToken).ConfigureAwait(false) ?? known;
        _activity.TryRemove(ours.Kind, out _);
        if (known.FileQuality is { } has)
        {
            // Back to what is here, or Radarr goes on looking by itself
            known.Json["qualityProfileId"] = (await Qualities.EnsureAsync(ConnectedAppKind.Radarr, has, false, cancellationToken).ConfigureAwait(false)).Id;
        }
        else
        {
            known.Json["monitored"] = false;
        }

        await _apps.SendAsync<JsonNode>(ConnectedAppKind.Radarr, HttpMethod.Put, Invariant($"/api/v3/movie/{known.AppId}"), known.Json, null, cancellationToken).ConfigureAwait(false);
        var downloads = (await GetQueueAsync(ours.Kind, _shortTimeout, cancellationToken).ConfigureAwait(false))
            .Where(i => IsWanted(ours.Kind, i, known.AppId, null))
            .Select(i => JsonValue.Create(ReadInt(i["id"])))
            .ToArray<JsonNode>();
        if (downloads.Length > 0)
        {
            await _apps.SendAsync<JsonNode>(ConnectedAppKind.Radarr, HttpMethod.Delete, "/api/v3/queue/bulk?removeFromClient=true&blocklist=false&skipRedownload=true", new JsonObject { ["ids"] = new JsonArray(downloads) }, null, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    // Tries again after something went wrong.
    public async Task RetryAsync(MediaRequestKind kind, KnownMedia known, IReadOnlyList<int>? seasons, MediaRequestProblem problem, CancellationToken cancellationToken)
    {
        var app = AppFor(kind);
        _activity.TryRemove(kind, out _);
        if (problem is MediaRequestProblem.NotInLibrary or MediaRequestProblem.ImportFailed or MediaRequestProblem.NoSpace or MediaRequestProblem.Paused or MediaRequestProblem.DownloaderNotAnswering)
        {
            // The download itself is fine, so it only has to be looked at again
            await CommandAsync(app, new JsonObject { ["name"] = "RefreshMonitoredDownloads" }, cancellationToken).ConfigureAwait(false);
            await CommandAsync(app, new JsonObject { ["name"] = "ProcessMonitoredDownloads" }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (problem is MediaRequestProblem.DownloadFailed or MediaRequestProblem.Stalled or MediaRequestProblem.Slow)
        {
            // Another one has to be found, so this one goes on the list of those that don't work
            var broken = (await GetQueueAsync(kind, _shortTimeout, cancellationToken).ConfigureAwait(false))
                .Where(i => IsWanted(kind, i, known.AppId, seasons))
                .Select(i => JsonValue.Create(ReadInt(i["id"])))
                .ToArray<JsonNode>();
            if (broken.Length > 0)
            {
                await _apps.SendAsync<JsonNode>(app, HttpMethod.Delete, "/api/v3/queue/bulk?removeFromClient=true&blocklist=true&skipRedownload=true", new JsonObject { ["ids"] = new JsonArray(broken) }, null, cancellationToken).ConfigureAwait(false);
            }
        }

        await LookForAsync(kind, known, seasons, cancellationToken).ConfigureAwait(false);
    }

    // Gets what the search sites have right now. This can take a minute.
    public async Task<IReadOnlyList<MediaCopy>> GetCopiesAsync(MediaRequestKind kind, KnownMedia known, int? season, CancellationToken cancellationToken)
    {
        var path = kind == MediaRequestKind.Movie ? Invariant($"/api/v3/release?movieId={known.AppId}") : Invariant($"/api/v3/release?seriesId={known.AppId}&seasonNumber={season ?? 1}");
        return MediaCopy.Read(await _apps.SendAsync<JsonArray>(AppFor(kind), HttpMethod.Get, path, null, _copiesTimeout, cancellationToken).ConfigureAwait(false));
    }

    // Goes on with slow downloads, because there is nothing better.
    public void Keep(IReadOnlyList<string> downloadIds)
    {
        foreach (var id in downloadIds)
        {
            _pace.Keep(id);
        }
    }

    // Asks later whether there is another copy, because nobody could say.
    public void Postpone(IReadOnlyList<string> downloadIds)
    {
        foreach (var id in downloadIds)
        {
            _pace.Postpone(id);
        }
    }

    // Gets how far something is.
    public async Task<MediaStatus> GetStatusAsync(MediaRequestKind kind, KnownMedia known, IReadOnlyList<int>? seasons, DateTime searched, CancellationToken cancellationToken)
    {
        var activity = await GetActivityAsync(kind, cancellationToken).ConfigureAwait(false);
        var status = MediaStatus.Read(
            kind,
            known,
            known.GetWanted(seasons, false),
            activity.Queue.Where(i => IsWanted(kind, i, known.AppId, seasons)).ToList(),
            activity.Searching.Contains(known.AppId),
            searched,
            _pace.Get);
        if (status.Problem != MediaRequestProblem.NothingFound)
        {
            return status;
        }

        var path = Invariant($"/api/v3/history/{(kind == MediaRequestKind.Movie ? "movie?movieId" : "series?seriesId")}={known.AppId}");
        var history = await _apps.SendAsync<JsonArray>(AppFor(kind), HttpMethod.Get, path, null, _shortTimeout, cancellationToken).ConfigureAwait(false);
        var last = (history ?? []).OfType<JsonObject>().OrderByDescending(i => MediaStatus.ReadDate(i["date"])).FirstOrDefault();

        // What failed before somebody tried again says nothing about this time
        return last?["eventType"]?.ToString() == "downloadFailed" && MediaStatus.ReadDate(last["date"]) >= searched
            ? status with { Problem = MediaRequestProblem.DownloadFailed, Detail = last["data"]?["message"]?.ToString() }
            : status with { Detail = activity.Trouble };
    }

    // Gets how much of everything being downloaded is there, from 0 to 100, by the number at TMDB or TheTVDB.
    public async Task<IReadOnlyDictionary<int, int>> GetProgressAsync(MediaRequestKind kind, CancellationToken cancellationToken)
    {
        var (media, number) = kind == MediaRequestKind.Movie ? ("movie", "tmdbId") : ("series", "tvdbId");
        return (await GetActivityAsync(kind, cancellationToken).ConfigureAwait(false)).Queue
            .GroupBy(i => ReadInt(i[media]?[number]))
            .Where(i => i.Key > 0 && i.Sum(record => ReadDouble(record["size"])) > 0)
            .ToDictionary(
                i => i.Key,
                i => (int)Math.Clamp(100 * (1 - (i.Sum(record => ReadDouble(record["sizeleft"])) / i.Sum(record => ReadDouble(record["size"])))), 0, 100));
    }

    // Gets how much room there is for new files, and how much of it is taken by what is still coming.
    public async Task<(string? Folder, long? Free, long Coming)> GetSpaceAsync(MediaRequestKind kind, CancellationToken cancellationToken)
    {
        var app = AppFor(kind);
        var folders = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, "/api/v3/rootfolder", null, _shortTimeout, cancellationToken).ConfigureAwait(false);
        var chosen = _apps.Options.Get(app).RootFolder;
        var all = (folders ?? []).OfType<JsonObject>().ToList();
        var folder = all.FirstOrDefault(i => string.Equals(i["path"]?.ToString(), chosen, StringComparison.Ordinal)) ?? all.FirstOrDefault();
        var queue = await GetQueueAsync(kind, _shortTimeout, cancellationToken).ConfigureAwait(false);

        // Several episodes in one download each say how much is left of all of it
        var coming = queue
            .GroupBy(i => i["downloadId"]?.ToString() ?? i["id"]?.ToString())
            .Sum(i => i.Max(part => ReadDouble(part["sizeleft"])));
        return (folder?["path"]?.ToString(), folder?["freeSpace"] is null ? null : (long)ReadDouble(folder["freeSpace"]), (long)coming);
    }

    internal static int ReadInt(JsonNode? node) => (int)ReadDouble(node);

    internal static bool ReadBool(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var result) && result;

    internal static double ReadDouble(JsonNode? node)
        => node is JsonValue value && double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static bool IsWanted(MediaRequestKind kind, JsonObject record, int appId, IReadOnlyList<int>? seasons)
        => kind == MediaRequestKind.Movie
            ? ReadInt(record["movieId"]) == appId
            : ReadInt(record["seriesId"]) == appId && (seasons is null || seasons.Contains(ReadInt(record["seasonNumber"])));

    private async Task<MediaChange> TurnOnAsync(MediaRequestKind kind, KnownMedia known, IReadOnlyList<int>? seasons, bool wantsNewEpisodes, MediaQuality? quality, bool replacesFile, bool isChange, CancellationToken cancellationToken)
    {
        var isMovie = kind == MediaRequestKind.Movie;
        if (isMovie && known.HasFile && !replacesFile)
        {
            return new MediaChange(known.AppId, false, false, false, []);
        }

        var profile = quality is { } wanted ? await Qualities.EnsureAsync(AppFor(kind), wanted, replacesFile || isChange, cancellationToken).ConfigureAwait(false) : null;
        var isOtherQuality = profile is not null && profile.Id != known.ProfileId;
        if (isOtherQuality)
        {
            known.Json["qualityProfileId"] = profile!.Id;
        }

        var wasWatched = known.IsWatched;
        var markedBefore = known.WatchedSeasons;
        List<int> turnedOn = [];
        foreach (var season in isMovie ? [] : KnownMedia.GetSeasons(known.Json))
        {
            var number = ReadInt(season["seasonNumber"]);

            // Nothing is looked for in a series that is turned off, whatever its seasons say
            var isOn = wasWatched && ReadBool(season["monitored"]);
            var isWanted = seasons is null || seasons.Contains(number);
            season["monitored"] = isOn || isWanted;
            if (isWanted && !isOn)
            {
                turnedOn.Add(number);
            }
        }

        var turnsOnNew = !isMovie && wantsNewEpisodes && known.Json["monitorNewItems"]?.ToString() == "none";
        if (turnsOnNew)
        {
            known.Json["monitorNewItems"] = "all";
        }

        if (!wasWatched || turnedOn.Count > 0 || turnsOnNew || isOtherQuality)
        {
            known.Json["monitored"] = true;
            await _apps.SendAsync<JsonNode>(AppFor(kind), HttpMethod.Put, Invariant($"/api/v3/{(isMovie ? "movie" : "series")}/{known.AppId}"), known.Json, null, cancellationToken).ConfigureAwait(false);
        }

        if (isOtherQuality && await DropOthersAsync(kind, known.AppId, profile!, cancellationToken).ConfigureAwait(false) is { Count: > 0 } dropped && !isMovie)
        {
            // Those seasons were on their way for others, who still want them
            seasons = seasons?.Union(dropped).ToList();
        }

        await LookForAsync(kind, known, seasons, cancellationToken).ConfigureAwait(false);
        return new MediaChange(known.AppId, false, !wasWatched, turnsOnNew, turnedOn, wasWatched || isMovie ? null : markedBefore);
    }

    // Stops what comes in a quality that is not wanted any more. Gets the seasons that were in it.
    private async Task<IReadOnlyList<int>> DropOthersAsync(MediaRequestKind kind, int appId, MediaQualities.Profile profile, CancellationToken cancellationToken)
    {
        var others = (await GetQueueAsync(kind, _shortTimeout, cancellationToken).ConfigureAwait(false))
            .Where(i => IsWanted(kind, i, appId, null) && MediaQualities.Of(i["quality"]?["quality"]) is { } its && !profile.Allowed.Contains(its))
            .Where(i => i["trackedDownloadState"]?.ToString() is not ("importing" or "imported"))
            .ToList();
        if (others.Count > 0)
        {
            var ids = new JsonArray([.. others.Select(i => JsonValue.Create(ReadInt(i["id"])))]);
            await _apps.SendAsync<JsonNode>(AppFor(kind), HttpMethod.Delete, "/api/v3/queue/bulk?removeFromClient=true&blocklist=false&skipRedownload=true", new JsonObject { ["ids"] = ids }, null, cancellationToken).ConfigureAwait(false);
        }

        return others.Select(i => ReadInt(i["seasonNumber"])).Where(i => i > 0).Distinct().ToList();
    }

    private async Task LookForAsync(MediaRequestKind kind, KnownMedia known, IReadOnlyList<int>? seasons, CancellationToken cancellationToken)
    {
        if (kind == MediaRequestKind.Movie)
        {
            await CommandAsync(ConnectedAppKind.Radarr, new JsonObject { ["name"] = "MoviesSearch", ["movieIds"] = new JsonArray(known.AppId) }, cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var season in known.GetWanted(seasons, false).Where(i => i.IsOut && !i.HasFile).Select(i => i.Season).Distinct().Order())
        {
            await CommandAsync(ConnectedAppKind.Sonarr, new JsonObject { ["name"] = "SeasonSearch", ["seriesId"] = known.AppId, ["seasonNumber"] = season }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until a search is over and its result is in the queue.
    /// The app would download what it finds later on, even when the film or series is gone by then.
    /// </summary>
    private async Task SettleAsync(MediaRequestKind kind, int appId, DateTime searched, CancellationToken cancellationToken)
    {
        var app = AppFor(kind);
        var end = DateTime.UtcNow + _settleTime;
        var wasBusy = false;
        while (await IsBusyAsync().ConfigureAwait(false))
        {
            wasBusy = true;
            if (DateTime.UtcNow > end)
            {
                throw new ConnectedAppException(ConnectedAppState.Error, Invariant($"{app} is still searching"));
            }

            await Task.Delay(_lookEvery, cancellationToken).ConfigureAwait(false);
        }

        if (!wasBusy && DateTime.UtcNow - searched > MediaStatus.SearchTime)
        {
            return;
        }

        // New downloads are only in the queue after the app has looked at the download program
        var command = await _apps.SendAsync<JsonObject>(app, HttpMethod.Post, "/api/v3/command", new JsonObject { ["name"] = "RefreshMonitoredDownloads" }, null, cancellationToken).ConfigureAwait(false);
        while (ReadInt(command?["id"]) is > 0 and var id && command!["status"]?.ToString() is "queued" or "started" && DateTime.UtcNow < end)
        {
            await Task.Delay(_lookEvery, cancellationToken).ConfigureAwait(false);
            command = await _apps.SendAsync<JsonObject>(app, HttpMethod.Get, Invariant($"/api/v3/command/{id}"), null, _shortTimeout, cancellationToken).ConfigureAwait(false);
        }

        async Task<bool> IsBusyAsync()
        {
            var commands = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, "/api/v3/command", null, _shortTimeout, cancellationToken).ConfigureAwait(false);

            // What was just added is read first and looked for after that
            return (commands ?? []).OfType<JsonObject>().Any(i => IsRunning(i) && i["name"]?.ToString() is "MoviesSearch" or "SeriesSearch" or "SeasonSearch" or "MissingEpisodeSearch" or "RefreshMovie" or "RefreshSeries" && GetMediaIds(i).Contains(appId));
        }
    }

    private static bool IsRunning(JsonObject command) => command["status"]?.ToString() is "queued" or "started";

    private static IEnumerable<int> GetMediaIds(JsonObject command)
        => (command["body"]?["movieIds"] as JsonArray ?? [])
            .Concat(command["body"]?["seriesIds"] as JsonArray ?? [])
            .Select(ReadInt)
            .Append(ReadInt(command["body"]?["seriesId"]))
            .Where(i => i > 0);

    private Task CommandAsync(ConnectedAppKind app, JsonObject command, CancellationToken cancellationToken)
        => _apps.SendAsync<JsonNode>(app, HttpMethod.Post, "/api/v3/command", command, null, cancellationToken);

    private async Task<IReadOnlyList<JsonObject>> GetQueueAsync(MediaRequestKind kind, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var path = "/api/v3/queue?pageSize=1000&" + (kind == MediaRequestKind.Movie ? "includeMovie=true" : "includeSeries=true");
        var queue = await _apps.SendAsync<JsonObject>(AppFor(kind), HttpMethod.Get, path, null, timeout, cancellationToken).ConfigureAwait(false);
        return (queue?["records"] as JsonArray ?? []).OfType<JsonObject>().ToList();
    }

    // Many people look at the same time, so what the app does is only asked every few seconds.
    private async Task<Activity> GetActivityAsync(MediaRequestKind kind, CancellationToken cancellationToken)
    {
        if (!_activity.TryGetValue(kind, out var known) || DateTime.UtcNow - known.Date > _maxAge)
        {
            // Not cancelled with one of those who wait for it
            known = (DateTime.UtcNow, ReadActivityAsync(kind));
            _activity[kind] = known;
        }

        return await known.Activity.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Activity> ReadActivityAsync(MediaRequestKind kind)
    {
        var app = AppFor(kind);
        var queue = await GetQueueAsync(kind, _shortTimeout, CancellationToken.None).ConfigureAwait(false);
        var commands = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, "/api/v3/command", null, _shortTimeout, CancellationToken.None).ConfigureAwait(false);
        var health = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, "/api/v3/health", null, _shortTimeout, CancellationToken.None).ConfigureAwait(false);
        var searching = (commands ?? [])
            .OfType<JsonObject>()
            .Where(i => IsRunning(i) && i["name"]?.ToString() is "MoviesSearch" or "SeriesSearch" or "SeasonSearch")
            .SelectMany(GetMediaIds)
            .ToHashSet();
        _pace.Note(app.ToString(), queue
            .Where(i => i["downloadId"] is not null)
            .GroupBy(i => i["downloadId"]!.ToString())
            .ToDictionary(i => i.Key, i => (i.Max(part => ReadDouble(part["sizeleft"])), i.Any(part => part["status"]?.ToString() is "downloading" or "warning")), StringComparer.Ordinal));
        if (queue.Any(i => i["status"]?.ToString() == "downloading"))
        {
            // The app itself only looks every minute or so, which is too seldom for somebody who watches the percentage
            await CommandAsync(app, new JsonObject { ["name"] = "RefreshMonitoredDownloads" }, CancellationToken.None).ConfigureAwait(false);
        }

        var trouble = (health ?? [])
            .OfType<JsonObject>()
            .Where(i => i["source"]?.ToString() is { } source && (source.StartsWith("Indexer", StringComparison.Ordinal) || source.StartsWith("DownloadClient", StringComparison.Ordinal)))
            .Select(i => i["message"]?.ToString())
            .FirstOrDefault();
        return new Activity(queue, searching, trouble);
    }

    private async Task<JsonObject?> LookUpAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
    {
        if (kind == MediaRequestKind.Movie)
        {
            return await _apps.SendAsync<JsonObject>(ConnectedAppKind.Radarr, HttpMethod.Get, Invariant($"/api/v3/movie/lookup/tmdb?tmdbId={externalId}"), null, _searchTimeout, cancellationToken).ConfigureAwait(false);
        }

        var found = await _apps.SendAsync<JsonArray>(ConnectedAppKind.Sonarr, HttpMethod.Get, Invariant($"/api/v3/series/lookup?term=tvdb%3A{externalId}"), null, _searchTimeout, cancellationToken).ConfigureAwait(false);
        return (found ?? []).OfType<JsonObject>().FirstOrDefault(i => ReadInt(i["tvdbId"]) == externalId);
    }

    private async Task<T> GetFirstAsync<T>(ConnectedAppKind app, string path, Func<JsonObject, T> read, string what, CancellationToken cancellationToken)
    {
        var all = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, path, null, null, cancellationToken).ConfigureAwait(false);
        return (all ?? []).OfType<JsonObject>().FirstOrDefault() is { } first
            ? read(first)
            : throw new ConnectedAppException(ConnectedAppState.Error, string.Format(CultureInfo.InvariantCulture, "{0} has no {1} set up", app, what));
    }

    private sealed record Activity(IReadOnlyList<JsonObject> Queue, IReadOnlySet<int> Searching, string? Trouble);
}
