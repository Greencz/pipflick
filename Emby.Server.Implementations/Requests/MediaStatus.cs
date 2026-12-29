using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// How far a film or some seasons of a series are, read from what Radarr or Sonarr says.
/// </summary>
internal sealed record MediaStatus(
    MediaRequestStep Step,
    int? Progress = null,
    int? MinutesLeft = null,
    MediaRequestProblem Problem = MediaRequestProblem.None,
    string? Detail = null,
    DateTime? DateOut = null,
    long? Size = null,
    long? SizeLeft = null,
    MediaQuality? Quality = null,
    DateTime? DateNextTry = null)
{
    // Looking takes a while, and what was found needs a moment to turn up in the queue.
    public static readonly TimeSpan SearchTime = TimeSpan.FromMinutes(2);

    // Whether anything of it is in the queue, also when it only has to be put in its place.
    public bool IsInQueue { get; init; }

    // The slow downloads, for when another copy has to be tried.
    public IReadOnlyList<string> DownloadIds { get; init; } = [];

    // The names of the copies that are being downloaded.
    public IReadOnlyList<string> Copies { get; init; } = [];

    /// <summary>
    /// Reads how far it is.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="media">The film or series.</param>
    /// <param name="wanted">The episodes that are wanted, also those that are not out yet.</param>
    /// <param name="queue">What is being downloaded of it.</param>
    /// <param name="isSearching">Whether the app is looking for it right now.</param>
    /// <param name="searched">When it was last looked for.</param>
    /// <param name="getPace">Says whether a download is slow, and when another copy is tried.</param>
    /// <returns>The status.</returns>
    public static MediaStatus Read(MediaRequestKind kind, KnownMedia media, IReadOnlyList<KnownEpisode> wanted, IReadOnlyList<JsonObject> queue, bool isSearching, DateTime searched, Func<string, (bool IsSlow, DateTime? NextTry)> getPace)
    {
        if (queue.Count > 0)
        {
            return ReadQueue(queue, getPace);
        }

        if (kind == MediaRequestKind.Movie)
        {
            if (media.HasFile)
            {
                return new MediaStatus(MediaRequestStep.Importing);
            }

            if (media.Json["isAvailable"] is not null && !MediaDownloader.ReadBool(media.Json["isAvailable"]))
            {
                return new MediaStatus(MediaRequestStep.NotOutYet, DateOut: GetReleaseDate(media.Json));
            }
        }
        else if (media.Episodes.Count > 0 && !wanted.Any(i => i.IsOut && !i.HasFile))
        {
            // Everything that is out was downloaded. Whether the rest can come depends on the calendar.
            return wanted.Any(i => !i.HasFile) || wanted.Count == 0
                ? new MediaStatus(MediaRequestStep.NotOutYet, DateOut: wanted.Where(i => !i.HasFile).Min(i => i.DateOut))
                : new MediaStatus(MediaRequestStep.Importing);
        }

        return isSearching || DateTime.UtcNow - searched < SearchTime
            ? new MediaStatus(MediaRequestStep.Searching)
            : new MediaStatus(MediaRequestStep.Searching, Problem: MediaRequestProblem.NothingFound);
    }

    // Gets when a film comes out, or null when it was shown somewhere already.
    internal static DateTime? GetPremiere(JsonObject film)
    {
        var first = new[] { "inCinemas", "digitalRelease", "physicalRelease" }.Select(i => ReadDate(film[i])).Min();
        return first > DateTime.UtcNow ? first : null;
    }

    // Gets when a film can be had, which is not when it comes to the cinemas. Long before that only the cinemas have a date.
    private static DateTime? GetReleaseDate(JsonObject film)
    {
        var dates = new[] { "digitalRelease", "physicalRelease" }.Select(i => ReadDate(film[i])).Where(i => i is not null).ToList();
        return dates.Count > 0 ? dates.Min() : GetPremiere(film);
    }

    internal static DateTime? ReadDate(JsonNode? node)
        => DateTime.TryParse(node?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date) ? date : null;

    private static MediaStatus ReadQueue(IReadOnlyList<JsonObject> queue, Func<string, (bool IsSlow, DateTime? NextTry)> getPace)
    {
        var status = ReadHealth(queue);
        if (status.Step != MediaRequestStep.Downloading)
        {
            return status with { IsInQueue = true };
        }

        var ids = queue.Select(i => i["downloadId"]?.ToString()).OfType<string>().Distinct().ToList();
        var slow = ids.Select(id => (Id: id, Pace: getPace(id))).Where(i => i.Pace.IsSlow).ToList();

        // Several episodes in one download each say how big all of it is
        var parts = queue.GroupBy(i => i["downloadId"]?.ToString() ?? i["id"]?.ToString()).Select(i => i.First()).ToList();
        status = status with
        {
            IsInQueue = true,
            Size = (long)parts.Sum(i => MediaDownloader.ReadDouble(i["size"])),
            SizeLeft = (long)parts.Sum(i => MediaDownloader.ReadDouble(i["sizeleft"])),
            Quality = parts.Select(i => MediaQualities.Of(i["quality"]?["quality"])).Max()
        };

        // One slow part does not matter as long as others move
        if (slow.Count == 0 || slow.Count < ids.Count || status.Problem is not (MediaRequestProblem.None or MediaRequestProblem.Stalled))
        {
            return status;
        }

        return status with
        {
            Problem = status.Problem == MediaRequestProblem.None ? MediaRequestProblem.Slow : status.Problem,
            DateNextTry = slow.Any(i => i.Pace.NextTry is null) ? null : slow.Max(i => i.Pace.NextTry),
            DownloadIds = slow.Select(i => i.Id).ToList(),
            Copies = queue.Select(i => i["title"]?.ToString()).OfType<string>().Distinct().ToList()
        };
    }

    private static MediaStatus ReadHealth(IReadOnlyList<JsonObject> queue)
    {
        var records = queue.Select(i => (Json: i, Problem: GetProblem(i))).ToList();
        var healthy = records.Where(i => i.Problem == MediaRequestProblem.None).Select(i => i.Json).ToList();

        // One broken part does not matter as long as others move
        var counted = healthy.Count > 0 ? healthy : queue;
        var size = counted.Sum(i => MediaDownloader.ReadDouble(i["size"]));
        int? progress = size > 0 ? (int)Math.Clamp(100 * (1 - (counted.Sum(i => MediaDownloader.ReadDouble(i["sizeleft"])) / size)), 0, 100) : null;
        var step = GetStep(counted);
        if (healthy.Count == 0)
        {
            var (json, problem) = records[0];
            return new MediaStatus(step, step == MediaRequestStep.Downloading ? progress : null, Problem: problem, Detail: GetMessages(json).FirstOrDefault());
        }

        var left = healthy
            .Select(i => TimeSpan.TryParse(i["timeleft"]?.ToString(), CultureInfo.InvariantCulture, out var time) ? time : TimeSpan.Zero)
            .Max();
        return step == MediaRequestStep.Downloading
            ? new MediaStatus(step, progress, left > TimeSpan.Zero ? (int)Math.Ceiling(left.TotalMinutes) : null)
            : new MediaStatus(step);
    }

    private static MediaRequestStep GetStep(IReadOnlyList<JsonObject> queue)
    {
        if (queue.All(i => i["trackedDownloadState"]?.ToString() is "importPending" or "importing" or "importBlocked" or "imported"))
        {
            return MediaRequestStep.Importing;
        }

        return queue.All(i => i["status"]?.ToString() is "queued" or "delay" or "unknown") ? MediaRequestStep.Queued : MediaRequestStep.Downloading;
    }

    private static MediaRequestProblem GetProblem(JsonObject record)
    {
        var status = record["status"]?.ToString();
        var state = record["trackedDownloadState"]?.ToString();
        var health = record["trackedDownloadStatus"]?.ToString();
        if (status is "downloadClientUnavailable")
        {
            return MediaRequestProblem.DownloaderNotAnswering;
        }

        if (GetMessages(record).Any(i => i.Contains("free space", StringComparison.OrdinalIgnoreCase) || i.Contains("disk full", StringComparison.OrdinalIgnoreCase) || i.Contains("no space", StringComparison.OrdinalIgnoreCase)))
        {
            return MediaRequestProblem.NoSpace;
        }

        if (status is "failed" || state is "failed" or "failedPending")
        {
            return MediaRequestProblem.DownloadFailed;
        }

        if (state is "importBlocked" || (state is "importPending" && health is "warning" or "error"))
        {
            return MediaRequestProblem.ImportFailed;
        }

        if (status is "paused")
        {
            return MediaRequestProblem.Paused;
        }

        return status is "warning" || health is "error" ? MediaRequestProblem.Stalled : MediaRequestProblem.None;
    }

    private static IEnumerable<string> GetMessages(JsonObject record)
        => (record["statusMessages"] as JsonArray ?? [])
            .SelectMany(i => (i?["messages"] as JsonArray ?? []).Select(message => message?.ToString()))
            .Append(record["errorMessage"]?.ToString())
            .OfType<string>()
            .Where(i => i.Length > 0);
}
