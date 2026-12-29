using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Entities;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// A film or series as Radarr or Sonarr knows it.
/// </summary>
internal sealed record FoundMedia(
    MediaRequestKind Kind,
    int ExternalId,
    string Title,
    int? Year,
    string? Overview,
    string? PosterUrl,
    IReadOnlyList<int> Seasons,
    bool IsOnItsWay,
    int Votes,
    IReadOnlyDictionary<string, string> ProviderIds,
    bool IsEnded = false,
    DateTime? DateOut = null,
    int? Minutes = null,
    double? Rating = null)
{
    // Just enough to look for it in the library
    public static FoundMedia Of(MediaRequestKind kind, int externalId, string? title = null)
    {
        var provider = (kind == MediaRequestKind.Movie ? MetadataProvider.Tmdb : MetadataProvider.Tvdb).ToString();
        return new FoundMedia(kind, externalId, title ?? string.Empty, null, null, null, [], false, 0, new Dictionary<string, string> { [provider] = externalId.ToString(CultureInfo.InvariantCulture) });
    }

    public static FoundMedia? Read(MediaRequestKind kind, JsonObject json)
    {
        var isMovie = kind == MediaRequestKind.Movie;
        var externalId = MediaDownloader.ReadInt(json[isMovie ? "tmdbId" : "tvdbId"]);
        var title = json["title"]?.ToString();
        if (externalId <= 0 || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(MetadataProvider provider, string name)
        {
            if (json[name]?.ToString() is { Length: > 0 } id && id != "0")
            {
                ids[provider.ToString()] = id;
            }
        }

        Add(MetadataProvider.Tmdb, "tmdbId");
        Add(MetadataProvider.Imdb, "imdbId");
        Add(MetadataProvider.Tvdb, "tvdbId");

        var year = MediaDownloader.ReadInt(json["year"]);
        var isKnown = MediaDownloader.ReadInt(json["id"]) > 0;
        var poster = Shrink(json["remotePoster"]?.ToString() ?? FindPoster(json));
        if (year <= 0 && poster is null)
        {
            // Entries somebody started and nobody finished
            return null;
        }

        var ratings = json["ratings"];
        var overview = json["overview"]?.ToString();
        var votes = isMovie ? ratings?["tmdb"] : ratings;
        return new FoundMedia(
            kind,
            externalId,
            title,
            year > 0 ? year : null,
            string.IsNullOrWhiteSpace(overview) ? null : overview,
            poster,
            KnownMedia.GetSeasons(json).Select(i => MediaDownloader.ReadInt(i["seasonNumber"])).Order().ToList(),
            isKnown && (MediaDownloader.ReadBool(json["monitored"]) || MediaDownloader.ReadInt(json["movieFileId"]) > 0),
            MediaDownloader.ReadInt(isMovie ? ratings?["imdb"]?["votes"] ?? ratings?["tmdb"]?["votes"] : ratings?["votes"]),
            ids,
            MediaDownloader.ReadBool(json["ended"]),
            isMovie ? MediaStatus.GetPremiere(json) : null,
            MediaDownloader.ReadInt(json["runtime"]) is > 0 and var minutes ? minutes : null,
            TmdbCatalog.GetRating(MediaDownloader.ReadDouble(votes?["value"]), MediaDownloader.ReadInt(votes?["votes"])));
    }

    // Looking something up by its number gives only the list of all pictures
    private static string? FindPoster(JsonObject json)
        => (json["images"] as JsonArray ?? []).FirstOrDefault(i => i?["coverType"]?.ToString() == "poster")?["remoteUrl"]?.ToString();

    /// <summary>
    /// The posters are given in full size, which is a lot for a phone.
    /// </summary>
    private static string? Shrink(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        if (uri.Host == "image.tmdb.org")
        {
            return url!.Replace("/t/p/original/", "/t/p/w342/", StringComparison.Ordinal);
        }

        return uri.Host == "artworks.thetvdb.com" && uri.AbsolutePath.StartsWith("/banners/v4/", StringComparison.Ordinal) && url!.EndsWith(".jpg", StringComparison.Ordinal) && !url.EndsWith("_t.jpg", StringComparison.Ordinal)
            ? url[..^4] + "_t.jpg"
            : url;
    }
}
