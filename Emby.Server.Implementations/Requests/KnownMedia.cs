using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Jellyfin.Database.Implementations.Enums;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// A film or series that is in Radarr or Sonarr.
/// </summary>
internal sealed record KnownMedia(JsonObject Json, IReadOnlyList<KnownEpisode> Episodes)
{
    public int AppId => MediaDownloader.ReadInt(Json["id"]);

    public bool IsWatched => MediaDownloader.ReadBool(Json["monitored"]);

    public bool HasFile => MediaDownloader.ReadBool(Json["hasFile"]) || MediaDownloader.ReadInt(Json["statistics"]?["episodeFileCount"]) > 0;

    public int ProfileId => MediaDownloader.ReadInt(Json["qualityProfileId"]);

    // Gets the quality of the file of a film.
    public MediaQuality? FileQuality => HasFile ? MediaQualities.Of(Json["movieFile"]?["quality"]?["quality"]) : null;

    public bool IsEnded => MediaDownloader.ReadBool(Json["ended"]);

    public string? Folder => Json["path"]?.ToString();

    public IReadOnlyList<int> WatchedSeasons => GetSeasons(Json).Where(i => MediaDownloader.ReadBool(i["monitored"])).Select(i => MediaDownloader.ReadInt(i["seasonNumber"])).ToList();

    // Gets the seasons without the specials. Those only come when somebody turned them on in Sonarr.
    public static IReadOnlyList<JsonObject> GetSeasons(JsonObject series)
        => (series["seasons"] as JsonArray ?? []).OfType<JsonObject>().Where(i => MediaDownloader.ReadInt(i["seasonNumber"]) > 0).ToList();

    // Gets the episodes that have to be here before a request is done.
    // Who gets new episodes anyway does not have to wait for those that are not out yet.
    public IReadOnlyList<KnownEpisode> GetWanted(IReadOnlyList<int>? seasons, bool wantsNewEpisodes)
        => Episodes.Where(i => i.Season > 0 && (seasons is null || seasons.Contains(i.Season)) && (!wantsNewEpisodes || i.IsOut)).ToList();
}
