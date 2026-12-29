using System;
using System.Collections.Concurrent;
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
/// Translates between the qualities people know and the quality profiles of Radarr and Sonarr.
/// </summary>
internal sealed class MediaQualities : IDisposable
{
    private const string Path = "/api/v3/qualityprofile";
    private static readonly TimeSpan _keepProfiles = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _keepNumbers = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(8);

    // What a minute of film usually takes, in megabytes. What is set up in the app counts when it is less.
    private static readonly Dictionary<MediaQuality, double> _usualSizes = new() { [MediaQuality.Sd] = 8, [MediaQuality.Hd] = 20, [MediaQuality.FullHd] = 45, [MediaQuality.Uhd] = 130 };

    private readonly IConnectedApps _apps;
    private readonly SemaphoreSlim _createLock = new(1, 1);
    private readonly ConcurrentDictionary<ConnectedAppKind, (DateTime Date, IReadOnlyList<Profile> Profiles)> _profiles = new();
    private readonly ConcurrentDictionary<ConnectedAppKind, (DateTime Date, IReadOnlyDictionary<MediaQuality, double> Sizes, double? Speed)> _numbers = new();

    public MediaQualities(IConnectedApps apps)
    {
        _apps = apps;
    }

    // Reads {"resolution":720,"source":"bluray"}. Some DVDs come without a resolution.
    public static MediaQuality? Of(JsonNode? quality) => MediaDownloader.ReadInt(quality?["resolution"]) switch
    {
        >= 2000 => MediaQuality.Uhd,
        >= 1000 => MediaQuality.FullHd,
        >= 700 => MediaQuality.Hd,
        > 0 => MediaQuality.Sd,
        _ => quality?["source"]?.ToString() == "dvd" ? MediaQuality.Sd : null
    };

    public void Dispose() => _createLock.Dispose();

    // Gets the quality of what an administrator chose in the setup, or null when it could be anything.
    public async Task<MediaQuality?> GetChosenAsync(ConnectedAppKind app, CancellationToken cancellationToken)
    {
        var id = _apps.Options.Get(app).QualityProfileId;
        return id is null ? null : (await FindAsync(app, id.Value, cancellationToken).ConfigureAwait(false))?.Quality;
    }

    public async Task<Profile?> FindAsync(ConnectedAppKind app, int id, CancellationToken cancellationToken)
        => (await GetProfilesAsync(app, cancellationToken).ConfigureAwait(false)).FirstOrDefault(i => i.Id == id);

    /// <summary>
    /// Gets the profile for a quality, and makes it when it is not there yet.
    /// </summary>
    /// <param name="app">Radarr or Sonarr.</param>
    /// <param name="quality">The quality.</param>
    /// <param name="isStrict">Whether it has to be exactly this quality, and has to replace files that are here. Only our own profiles are sure to do that.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The profile.</returns>
    public async Task<Profile> EnsureAsync(ConnectedAppKind app, MediaQuality quality, bool isStrict, CancellationToken cancellationToken)
    {
        await _createLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = await GetProfilesAsync(app, cancellationToken).ConfigureAwait(false);
            var chosen = _apps.Options.Get(app).QualityProfileId;
            var name = GetName(quality);
            if ((isStrict ? null : all.FirstOrDefault(i => i.Id == chosen && i.Quality == quality)) is { } theirs)
            {
                return theirs;
            }

            if (all.FirstOrDefault(i => i.Name == name && i.Quality == quality) is { } ours)
            {
                return ours;
            }

            var profile = await _apps.SendAsync<JsonObject>(app, HttpMethod.Get, Path + "/schema", null, _timeout, cancellationToken).ConfigureAwait(false)
                ?? throw new ConnectedAppException(ConnectedAppState.Error, app + " has no qualities");
            Fill(profile, name, quality);
            var created = await _apps.SendAsync<JsonObject>(app, HttpMethod.Post, Path, profile, null, cancellationToken).ConfigureAwait(false);
            _profiles.TryRemove(app, out _);
            return Read(created ?? profile);
        }
        finally
        {
            _createLock.Release();
        }
    }

    // Gets how many megabytes a minute takes in each quality, and how many come in a second.
    public async Task<(IReadOnlyDictionary<MediaQuality, double> Sizes, double? Speed)> GetNumbersAsync(ConnectedAppKind app, CancellationToken cancellationToken)
    {
        if (_numbers.TryGetValue(app, out var known) && DateTime.UtcNow - known.Date < _keepNumbers)
        {
            return (known.Sizes, known.Speed);
        }

        var definitions = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, "/api/v3/qualitydefinition", null, _timeout, cancellationToken).ConfigureAwait(false);
        var sizes = _usualSizes.ToDictionary(i => i.Key, i =>
        {
            var preferred = (definitions ?? [])
                .Where(definition => Of(definition?["quality"]) == i.Key && definition!["quality"]!["name"]?.ToString().StartsWith("WEBDL", StringComparison.OrdinalIgnoreCase) == true)
                .Select(definition => MediaDownloader.ReadDouble(definition!["preferredSize"]))
                .FirstOrDefault();
            return preferred > 0 ? Math.Min(preferred, i.Value) : i.Value;
        });
        var history = await _apps.SendAsync<JsonObject>(app, HttpMethod.Get, "/api/v3/history?page=1&pageSize=100&sortKey=date&sortDirection=descending", null, _timeout, cancellationToken).ConfigureAwait(false);
        var speed = ReadSpeed(history?["records"] as JsonArray ?? []);
        _numbers[app] = (DateTime.UtcNow, sizes, speed);
        return (sizes, speed);
    }

    // From the moment something was sent to the download program until it was in its place, because that is what people wait for.
    internal static double? ReadSpeed(JsonArray history)
    {
        var speeds = history
            .OfType<JsonObject>()
            .Where(i => i["downloadId"] is not null)
            .GroupBy(i => i["downloadId"]!.ToString())
            .Select(i =>
            {
                var start = i.FirstOrDefault(record => record["eventType"]?.ToString() == "grabbed");
                var end = i.Where(record => record["eventType"]?.ToString() == "downloadFolderImported").Max(record => MediaStatus.ReadDate(record["date"]));
                var seconds = (end - MediaStatus.ReadDate(start?["date"]))?.TotalSeconds;
                var size = MediaDownloader.ReadDouble(start?["data"]?["size"]) / 1e6;
                return seconds > 0 && size > 0 ? size / seconds.Value : 0;
            })
            .Where(i => i > 0)
            .Order()
            .ToList();
        return speeds.Count == 0 ? null : speeds[speeds.Count / 2];
    }

    private static string GetName(MediaQuality quality) => "PipFlick: " + quality switch
    {
        MediaQuality.Uhd => "4K",
        MediaQuality.FullHd => "Full HD",
        MediaQuality.Hd => "HD",
        _ => "DVD"
    };

    private static IEnumerable<JsonNode?> GetLeaves(JsonNode? item)
        => item?["items"] is JsonArray { Count: > 0 } group ? group.Select(i => i?["quality"]) : [item?["quality"]];

    // Untouched copies of whole discs are far too big for what people see of it
    private static bool IsWhole(JsonNode? quality)
        => quality?["name"]?.ToString() is { } name && (name.Contains("Remux", StringComparison.OrdinalIgnoreCase) || name is "BR-DISK" or "Raw-HD" or "REGIONAL" or "DVDSCR" or "DVD-R");

    private static void Fill(JsonObject profile, string name, MediaQuality quality)
    {
        var items = (profile["items"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        profile["items"] = new JsonArray();

        // Sonarr's own order is not by lines everywhere, and only what stands higher replaces a file
        var ordered = items.Select((item, place) => (Item: item, Place: place, Quality: GetLeaves(item).Select(Of).FirstOrDefault())).OrderBy(i => i.Quality ?? 0).ThenBy(i => i.Place).ToList();
        var sorted = new JsonArray();
        int? cutoff = null;
        foreach (var (item, _, its) in ordered)
        {
            var isWanted = its == quality && !GetLeaves(item).Any(IsWhole);
            var copy = item.DeepClone().AsObject();
            copy["allowed"] = isWanted;
            foreach (var part in (copy["items"] as JsonArray ?? []).OfType<JsonObject>())
            {
                part["allowed"] = isWanted;
            }

            if (isWanted)
            {
                // The first one is good enough, or the app would go on replacing it
                cutoff ??= MediaDownloader.ReadInt(item["quality"]?["id"] ?? item["id"]);
            }

            sorted.Add(copy);
        }

        profile.Remove("id");
        profile["name"] = name;
        profile["items"] = sorted;
        profile["cutoff"] = cutoff ?? 0;
        profile["upgradeAllowed"] = true;
    }

    private static Profile Read(JsonObject profile)
    {
        var items = (profile["items"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var allowed = items.Where(i => MediaDownloader.ReadBool(i["allowed"])).SelectMany(GetLeaves).Select(Of).OfType<MediaQuality>().ToHashSet();
        var cutoff = MediaDownloader.ReadInt(profile["cutoff"]);
        var quality = items.Where(i => MediaDownloader.ReadInt(i["quality"]?["id"] ?? i["id"]) == cutoff).SelectMany(GetLeaves).Select(Of).FirstOrDefault();

        // "Any" takes whatever there is, so it stands for no quality at all
        var isAnything = allowed.Count == 0 || allowed.Max() - allowed.Min() > 1;
        return new Profile(MediaDownloader.ReadInt(profile["id"]), profile["name"]?.ToString() ?? string.Empty, isAnything ? null : quality, allowed);
    }

    private async Task<IReadOnlyList<Profile>> GetProfilesAsync(ConnectedAppKind app, CancellationToken cancellationToken)
    {
        if (_profiles.TryGetValue(app, out var known) && DateTime.UtcNow - known.Date < _keepProfiles)
        {
            return known.Profiles;
        }

        var found = await _apps.SendAsync<JsonArray>(app, HttpMethod.Get, Path, null, _timeout, cancellationToken).ConfigureAwait(false);
        var profiles = (found ?? []).OfType<JsonObject>().Select(Read).ToList();
        _profiles[app] = (DateTime.UtcNow, profiles);
        return profiles;
    }

    /// <summary>
    /// A quality profile of Radarr or Sonarr.
    /// </summary>
    /// <param name="Id">Its number there.</param>
    /// <param name="Name">Its name there.</param>
    /// <param name="Quality">The quality it stands for, or null when it takes anything.</param>
    /// <param name="Allowed">All qualities it takes.</param>
    internal sealed record Profile(int Id, string Name, MediaQuality? Quality, IReadOnlySet<MediaQuality> Allowed)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Name} ({Id})");
    }
}
