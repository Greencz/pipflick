using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Jellyfin.Server.Implementations.Tests.Requests;

/// <summary>
/// A Radarr and a Sonarr that remember what they are told.
/// </summary>
public sealed partial class FakeApps : IConnectedApps
{
    public const int Film = 19;
    public const int Show = 371980;

    private const string FilmJson = """{"title":"Metropolis","tmdbId":19,"imdbId":"tt0017136","year":1927,"isAvailable":true,"ratings":{"imdb":{"votes":190000}},"overview":"A city.","images":[{"coverType":"fanart","remoteUrl":"x"},{"coverType":"poster","remoteUrl":"https://image.tmdb.org/t/p/original/a.jpg"}]}""";
    private const string OthersJson = """{"title":"Metropolis","tmdbId":2,"year":2015,"ratings":{"imdb":{"votes":3}}},{"title":"metropolis","tmdbId":3}""";
    private const string ShowJson = """{"title":"Severance","tvdbId":371980,"tmdbId":95396,"year":2022,"ended":false,"monitorNewItems":"all","remotePoster":"https://artworks.thetvdb.com/banners/v4/series/1/posters/b.jpg","seasons":[{"seasonNumber":0,"monitored":false},{"seasonNumber":1,"monitored":true},{"seasonNumber":2,"monitored":true},{"seasonNumber":3,"monitored":true}]}""";

    private int _nextId = 7;

    public ConnectedAppsOptions Options { get; } = new();

    /// <summary>
    /// Gets everything that was changed, without the searches.
    /// </summary>
    public List<(HttpMethod Method, string Path, JsonNode? Body)> Sent { get; } = [];

    public List<JsonNode> Commands { get; } = [];

    public List<JsonObject> Movies { get; } = [];

    public List<JsonObject> Series { get; } = [];

    public List<JsonObject> Episodes { get; } = [];

    public List<JsonObject> Queue { get; } = [];

    public List<JsonObject> History { get; } = [];

    /// <summary>
    /// Gets or sets a search that finds a download after it was looked at this many times.
    /// </summary>
    public int LooksUntilFound { get; set; }

    public bool IsDown { get; set; }

    public bool IsFilmOut { get; set; } = true;

    public long FreeBytes { get; set; } = 900_000_000_000;

    public bool IsSet(ConnectedAppKind kind) => true;

    public void Save(ConnectedAppsOptions options) => throw new NotSupportedException();

    public string GetSavedKey(ConnectedAppKind kind, string url) => throw new NotSupportedException();

    public Task<ConnectedAppCheck> CheckAsync(ConnectedAppKind kind, string url, string apiKey, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<T?> SendAsync<T>(ConnectedAppKind kind, HttpMethod method, string path, object? body = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        => IsDown && kind == ConnectedAppKind.Radarr
            ? Task.FromException<T?>(new ConnectedAppException(ConnectedAppState.Unreachable, "No answer"))
            : Task.FromResult((T?)(object?)Answer(kind == ConnectedAppKind.Radarr, method, path, JsonSerializer.SerializeToNode(body)));

    /// <summary>
    /// Adds the series the way its owner would have done it.
    /// </summary>
    /// <param name="watched">The seasons that are looked for.</param>
    public void AddShow(params int[] watched)
    {
        var show = JsonNode.Parse(ShowJson)!.AsObject();
        show["monitored"] = watched.Length > 0;
        show["monitorNewItems"] = "none";
        Mark(show, watched);
        Add(Series, show);
    }

    /// <summary>
    /// Adds three episodes to every season. The last one of the last season is not out yet.
    /// </summary>
    public void AddEpisodes()
    {
        for (var season = 1; season <= 3; season++)
        {
            for (var number = 1; number <= 3; number++)
            {
                Episodes.Add(new JsonObject
                {
                    ["seriesId"] = Series[0]["id"]!.GetValue<int>(),
                    ["seasonNumber"] = season,
                    ["episodeNumber"] = number,
                    ["airDateUtc"] = DateTime.UtcNow.AddDays(season == 3 && number == 3 ? 5 : -100).ToString("O"),
                    ["hasFile"] = false
                });
            }
        }
    }

    public void SetFiles(int season, params int[] numbers)
    {
        foreach (var episode in Episodes.Where(i => i["seasonNumber"]!.GetValue<int>() == season && numbers.Contains(i["episodeNumber"]!.GetValue<int>())))
        {
            episode["hasFile"] = true;
        }
    }

    public void Download(int id, int mediaId, int? season = null, string status = "downloading", string state = "downloading", string health = "ok", string? message = null)
        => Queue.Add(new JsonObject
        {
            ["id"] = id,
            ["downloadId"] = "d" + id,
            [season is null ? "movieId" : "seriesId"] = mediaId,
            ["seasonNumber"] = season,
            ["movie"] = new JsonObject { ["tmdbId"] = Film },
            ["series"] = new JsonObject { ["tvdbId"] = Show },
            ["size"] = 200,
            ["sizeleft"] = 50,
            ["timeleft"] = "00:11:30",
            ["status"] = status,
            ["trackedDownloadState"] = state,
            ["trackedDownloadStatus"] = health,
            ["statusMessages"] = new JsonArray(new JsonObject { ["messages"] = message is null ? [] : new JsonArray(message) })
        });

    public string GetWatched() => string.Join(',', Series[0]["seasons"]!.AsArray().Where(i => i!["monitored"]!.GetValue<bool>()).Select(i => i!["seasonNumber"]!.GetValue<int>()));

    private static void Mark(JsonObject show, IReadOnlyCollection<int> watched)
    {
        foreach (var season in show["seasons"]!.AsArray())
        {
            season!["monitored"] = watched.Contains(season["seasonNumber"]!.GetValue<int>());
        }
    }

    private static JsonArray ToArray(IEnumerable<JsonNode> items) => new([.. items.Select(i => i.DeepClone())]);

    private JsonObject Add(List<JsonObject> to, JsonObject item)
    {
        item["id"] = _nextId++;
        to.Add(item);
        return item.DeepClone().AsObject();
    }

    [GeneratedRegex(@"[=/](\d+)(\?|$)")]
    private static partial Regex IdPattern();

    private JsonNode? Answer(bool isRadarr, HttpMethod method, string path, JsonNode? body)
    {
        var name = path.Split('?')[0]["/api/v3/".Length..];
        var id = IdPattern().Match(path) is { Success: true } match ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var all = isRadarr ? Movies : Series;
        if (method != HttpMethod.Get)
        {
            if (name == "command")
            {
                // This changes nothing, it only has the queue read again
                if (body!["name"]!.ToString() != "RefreshMonitoredDownloads")
                {
                    Commands.Add(body);
                }

                return null;
            }

            Sent.Add((method, path, body));
            if (name == "queue/bulk")
            {
                var ids = body!["ids"]!.AsArray().Select(i => i!.GetValue<int>()).ToList();
                Queue.RemoveAll(i => ids.Contains(i["id"]!.GetValue<int>()));
                return null;
            }

            if (method == HttpMethod.Post)
            {
                var added = body!.DeepClone().AsObject();
                added["isAvailable"] = IsFilmOut;
                return Add(all, added);
            }

            all.RemoveAll(i => i["id"]!.GetValue<int>() == id);
            if (method == HttpMethod.Put)
            {
                all.Add(body!.DeepClone().AsObject());
            }

            return null;
        }

        return name switch
        {
            "movie/lookup" => JsonNode.Parse($"[{OthersJson},{FilmJson}]"),
            "movie/lookup/tmdb" => id == Film ? JsonNode.Parse(FilmJson) : null,
            "series/lookup" => JsonNode.Parse($"[{ShowJson}]"),
            "movie" => ToArray(Movies.Where(i => i["tmdbId"]!.GetValue<int>() == id)),
            "series" => ToArray(Series.Where(i => i["tvdbId"]!.GetValue<int>() == id)),
            "command" => GetCommands(),
            "episode" => ToArray(Episodes),
            "queue" => new JsonObject { ["records"] = ToArray(Queue.Where(i => i["seasonNumber"] is null == isRadarr)) },
            "history/movie" or "history/series" => ToArray(History),
            "qualityprofile" => JsonNode.Parse("""[{"id":4,"name":"HD"}]"""),
            "rootfolder" => new JsonArray(new JsonObject { ["path"] = "/media/movies", ["freeSpace"] = FreeBytes }),
            _ => new JsonArray()
        };
    }

    private JsonArray GetCommands()
    {
        if (LooksUntilFound == 0)
        {
            return [];
        }

        var id = Movies[0]["id"]!.GetValue<int>();
        if (--LooksUntilFound == 0)
        {
            Download(500, id);
            return [];
        }

        return [new JsonObject { ["name"] = "MoviesSearch", ["status"] = "started", ["body"] = new JsonObject { ["movieIds"] = new JsonArray(id) } }];
    }
}
