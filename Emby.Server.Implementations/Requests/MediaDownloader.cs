using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Speaks with Radarr about films and with Sonarr about series.
/// </summary>
internal sealed class MediaDownloader
{
    private const int ResultsPerKind = 12;
    private static readonly TimeSpan _shortTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _searchTimeout = TimeSpan.FromSeconds(12);

    private readonly IConnectedApps _apps;

    public MediaDownloader(IConnectedApps apps)
    {
        _apps = apps;
    }

    public static ConnectedAppKind AppFor(MediaRequestKind kind) => kind == MediaRequestKind.Movie ? ConnectedAppKind.Radarr : ConnectedAppKind.Sonarr;

    public bool IsSet(MediaRequestKind kind) => _apps.IsSet(AppFor(kind));

    public async Task<IReadOnlyList<FoundMedia>> SearchAsync(MediaRequestKind kind, string term, CancellationToken cancellationToken)
    {
        var path = (kind == MediaRequestKind.Movie ? "/api/v3/movie/lookup?term=" : "/api/v3/series/lookup?term=") + Uri.EscapeDataString(term);
        var found = await _apps.SendAsync<JsonArray>(AppFor(kind), HttpMethod.Get, path, null, _searchTimeout, cancellationToken).ConfigureAwait(false);
        return (found ?? []).OfType<JsonObject>().Select(i => FoundMedia.Read(kind, i)).OfType<FoundMedia>().Take(ResultsPerKind).ToList();
    }

    public async Task<FoundMedia?> FindAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
        => await LookUpAsync(kind, externalId, cancellationToken).ConfigureAwait(false) is { } json ? FoundMedia.Read(kind, json) : null;

    // Has it looked for and downloaded, also when the app knows it but was told not to care about it.
    public async Task GetAsync(MediaRequestKind kind, int externalId, MediaRequestSeasons seasons, CancellationToken cancellationToken)
    {
        var app = AppFor(kind);
        var isMovie = kind == MediaRequestKind.Movie;
        var path = isMovie ? "/api/v3/movie" : "/api/v3/series";
        var json = await LookUpAsync(kind, externalId, cancellationToken).ConfigureAwait(false)
            ?? throw new ConnectedAppException(ConnectedAppState.Error, app + " no longer knows this title");

        var id = ReadInt(json["id"]);
        if (id > 0)
        {
            var known = await _apps.SendAsync<JsonObject>(app, HttpMethod.Get, Invariant($"{path}/{id}"), null, null, cancellationToken).ConfigureAwait(false) ?? json;
            if (isMovie && known["hasFile"]?.GetValue<bool>() == true)
            {
                return;
            }

            known["monitored"] = true;
            WatchSeasons(known, seasons, true);
            await _apps.SendAsync<JsonNode>(app, HttpMethod.Put, Invariant($"{path}/{id}"), known, null, cancellationToken).ConfigureAwait(false);
            JsonObject command = isMovie
                ? new() { ["name"] = "MoviesSearch", ["movieIds"] = new JsonArray(id) }
                : new() { ["name"] = "SeriesSearch", ["seriesId"] = id };
            await _apps.SendAsync<JsonNode>(app, HttpMethod.Post, "/api/v3/command", command, null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var options = _apps.Options.Get(app);
        json["qualityProfileId"] = options.QualityProfileId ?? await GetFirstAsync(app, "/api/v3/qualityprofile", i => ReadInt(i["id"]), "quality profile", cancellationToken).ConfigureAwait(false);
        json["rootFolderPath"] = string.IsNullOrEmpty(options.RootFolder)
            ? await GetFirstAsync(app, "/api/v3/rootfolder", i => i["path"]!.ToString(), "folder", cancellationToken).ConfigureAwait(false)
            : options.RootFolder;
        json["monitored"] = true;
        if (isMovie)
        {
            json["minimumAvailability"] = "released";
            json["addOptions"] = new JsonObject { ["searchForMovie"] = true };
        }
        else
        {
            json["seasonFolder"] = true;
            WatchSeasons(json, seasons, false);
            json["addOptions"] = new JsonObject
            {
                ["searchForMissingEpisodes"] = true,
                ["monitor"] = seasons switch
                {
                    MediaRequestSeasons.First => "firstSeason",
                    MediaRequestSeasons.Latest => "lastSeason",
                    _ => "all"
                }
            };
        }

        await _apps.SendAsync<JsonNode>(app, HttpMethod.Post, path, json, null, cancellationToken).ConfigureAwait(false);
    }

    // Gets how much of everything being downloaded is there, from 0 to 100, by the number at TMDB or TheTVDB.
    public async Task<IReadOnlyDictionary<int, int>> GetProgressAsync(MediaRequestKind kind, CancellationToken cancellationToken)
    {
        var (path, media, number) = kind == MediaRequestKind.Movie
            ? ("/api/v3/queue?pageSize=500&includeMovie=true", "movie", "tmdbId")
            : ("/api/v3/queue?pageSize=500&includeSeries=true", "series", "tvdbId");
        var queue = await _apps.SendAsync<JsonObject>(AppFor(kind), HttpMethod.Get, path, null, _shortTimeout, cancellationToken).ConfigureAwait(false);
        return (queue?["records"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .GroupBy(i => ReadInt(i[media]?[number]))
            .Where(i => i.Key > 0 && i.Sum(record => ReadDouble(record["size"])) > 0)
            .ToDictionary(
                i => i.Key,
                i => (int)Math.Clamp(100 * (1 - (i.Sum(record => ReadDouble(record["sizeleft"])) / i.Sum(record => ReadDouble(record["size"])))), 0, 100));
    }

    // Gets the folder of something that finished downloading, as the app sees it, or null while there is nothing.
    public async Task<string?> GetFinishedFolderAsync(MediaRequestKind kind, int externalId, CancellationToken cancellationToken)
    {
        var path = kind == MediaRequestKind.Movie ? Invariant($"/api/v3/movie?tmdbId={externalId}") : Invariant($"/api/v3/series?tvdbId={externalId}");
        var found = await _apps.SendAsync<JsonArray>(AppFor(kind), HttpMethod.Get, path, null, _shortTimeout, cancellationToken).ConfigureAwait(false);
        if (found?.FirstOrDefault() is not JsonObject json)
        {
            return null;
        }

        var hasFile = kind == MediaRequestKind.Movie
            ? json["hasFile"]?.GetValue<bool>() == true
            : ReadInt(json["statistics"]?["episodeFileCount"]) > 0;
        return hasFile ? json["path"]?.ToString() : null;
    }

    internal static int ReadInt(JsonNode? node) => (int)ReadDouble(node);

    private static double ReadDouble(JsonNode? node)
        => node is JsonValue value && double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>
    /// Marks the seasons to look for. Specials only come when somebody turned them on in Sonarr.
    /// </summary>
    private static void WatchSeasons(JsonObject series, MediaRequestSeasons wanted, bool keepOthers)
    {
        var seasons = (series["seasons"] as JsonArray ?? []).OfType<JsonObject>().Where(i => ReadInt(i["seasonNumber"]) > 0).ToList();
        if (seasons.Count == 0)
        {
            return;
        }

        var first = seasons.Min(i => ReadInt(i["seasonNumber"]));
        var last = seasons.Max(i => ReadInt(i["seasonNumber"]));
        foreach (var season in seasons)
        {
            var number = ReadInt(season["seasonNumber"]);
            var isWanted = wanted switch
            {
                MediaRequestSeasons.First => number == first,
                MediaRequestSeasons.Latest => number == last,
                _ => true
            };
            season["monitored"] = isWanted || (keepOthers && season["monitored"]?.GetValue<bool>() == true);
        }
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
}
