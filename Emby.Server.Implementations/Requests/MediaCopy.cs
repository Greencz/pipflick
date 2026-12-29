using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Jellyfin.Database.Implementations.Enums;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// One of the copies the search sites have.
/// </summary>
/// <param name="Title">Its name there.</param>
/// <param name="Quality">Its quality.</param>
/// <param name="Size">How big it is, in bytes.</param>
/// <param name="IsShared">Whether anybody shares it.</param>
/// <param name="IsWanted">Whether it could be taken, at least once what is in the queue is gone.</param>
/// <param name="IsOnlyOtherQuality">Whether its quality is all that speaks against it.</param>
internal sealed record MediaCopy(string Title, MediaQuality Quality, long Size, bool IsShared, bool IsWanted, bool IsOnlyOtherQuality)
{
    public static IReadOnlyList<MediaCopy> Read(JsonArray? found)
    {
        List<MediaCopy> copies = [];
        foreach (var json in (found ?? []).OfType<JsonObject>())
        {
            if (MediaQualities.Of(json["quality"]?["quality"]) is not { } quality || json["title"]?.ToString() is not { Length: > 0 } title)
            {
                continue;
            }

            var reasons = (json["rejections"] as JsonArray ?? []).Select(i => i?.ToString() ?? string.Empty).ToList();
            copies.Add(new MediaCopy(
                title,
                quality,
                (long)MediaDownloader.ReadDouble(json["size"]),
                json["protocol"]?.ToString() != "torrent" || MediaDownloader.ReadInt(json["seeders"]) > 0,
                reasons.All(i => i.Contains("in queue", StringComparison.OrdinalIgnoreCase)),
                reasons.Count > 0 && reasons.All(i => i.Contains("not wanted in profile", StringComparison.OrdinalIgnoreCase))));
        }

        return copies;
    }
}
