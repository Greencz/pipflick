using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Tries an address and a key, and finds out what is wrong and what is still missing.
/// </summary>
internal sealed partial class ConnectedAppProbe
{
    // The API that is used here came with these.
    private const int OldestVersion = 4;

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    // Listing the folders of a sleeping disk takes a while.
    private static readonly TimeSpan _detailTimeout = TimeSpan.FromSeconds(25);

    // Only these names are ever passed on, never what is really written there.
    private static readonly string[] _wellKnown = ["Radarr", "Sonarr", "Bazarr", "Prowlarr", "Lidarr", "Readarr", "Whisparr", "Jellyseerr", "Overseerr", "Seerr", "PipFlick", "Jellyfin", "Emby", "Plex", "Tautulli", "qBittorrent", "SABnzbd", "NZBGet", "Transmission", "Deluge"];

    private readonly ConnectedAppClient _client;

    public ConnectedAppProbe(ConnectedAppClient client)
    {
        _client = client;
    }

    public async Task<ConnectedAppCheck> RunAsync(ConnectedAppKind kind, string url, string key, CancellationToken cancellationToken)
    {
        try
        {
            var found = await FindAsync(kind, url, key, cancellationToken).ConfigureAwait(false);
            if (found.State == ConnectedAppState.Connected)
            {
                var check = kind == ConnectedAppKind.Bazarr
                    ? await ReadBazarrAsync(found, key, cancellationToken).ConfigureAwait(false)
                    : await ReadArrAsync(kind, found, key, cancellationToken).ConfigureAwait(false);
                return check with { BetterUrl = GetBetterUrl() };
            }

            return new ConnectedAppCheck(found.State, found.Version) { FoundApp = found.App, BetterUrl = GetBetterUrl() };

            string? GetBetterUrl() => string.Equals(found.Url, url, StringComparison.Ordinal) ? null : found.Url;
        }
        catch (ConnectedAppException ex)
        {
            return new ConnectedAppCheck(ex.State);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new ConnectedAppCheck(ConnectedAppState.WrongApp);
        }
    }

    /// <summary>
    /// The page that says which app this is. It is the same for all versions that can be used.
    /// </summary>
    /// <param name="kind">The app.</param>
    /// <returns>The path.</returns>
    public static string GetStatusPath(ConnectedAppKind kind) => kind == ConnectedAppKind.Bazarr ? "/api/system/status" : "/api/v3/system/status";

    private static string? ReadText(JsonNode? node) => node is JsonValue value ? value.ToString() : null;

    private static bool ReadBool(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var result) && result;

    private static int ReadInt(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : 0;

    private static JsonNode? Parse(ConnectedAppReply reply)
    {
        try
        {
            return reply.IsSuccess ? JsonNode.Parse(reply.Text) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static (string App, string? Version)? ReadIdentity(ConnectedAppReply reply)
    {
        if (Parse(reply) is not JsonObject json)
        {
            return null;
        }

        if (ReadText(json["appName"]) is { Length: > 0 } name)
        {
            return (name, ReadText(json["version"]));
        }

        return json["data"] is JsonObject data && ReadText(data["bazarr_version"]) is { Length: > 0 } version ? (nameof(ConnectedAppKind.Bazarr), version) : null;
    }

    private static bool HasFolder(string url) => new Uri(url).AbsolutePath != "/";

    private static bool Is(ConnectedAppKind kind, string? name) => string.Equals(name, kind.ToString(), StringComparison.OrdinalIgnoreCase);

    private static string? GetWellKnown(string? text) => text is null ? null : _wellKnown.FirstOrDefault(i => text.Contains(i, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("<title>([^<]{1,200})</title>", RegexOptions.IgnoreCase)]
    private static partial Regex TitleRegex();

    private Task<ConnectedAppReply> GetAsync(string url, string path, string? key, CancellationToken cancellationToken, TimeSpan? timeout = null)
        => _client.SendAsync(HttpMethod.Get, url, path, key, null, timeout ?? _timeout, ConnectedAppClient.SmallAnswer, cancellationToken);

    private async Task<ConnectedAppReply?> TryGetAsync(string url, string path, string? key, CancellationToken cancellationToken)
    {
        try
        {
            return await GetAsync(url, path, key, cancellationToken).ConfigureAwait(false);
        }
        catch (ConnectedAppException)
        {
            return null;
        }
    }

    private async Task<Found> FindAsync(ConnectedAppKind kind, string url, string key, CancellationToken cancellationToken)
    {
        var path = GetStatusPath(kind);
        var isSecure = url.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
        ConnectedAppReply reply;
        try
        {
            reply = await GetAsync(url, path, key, cancellationToken).ConfigureAwait(false);
        }
        catch (ConnectedAppException ex) when (isSecure && ex.State == ConnectedAppState.NoHttps)
        {
            // Without the key, because this way everybody in the network could read it
            var plain = "http" + url["https".Length..];
            var answer = await TryGetAsync(plain, "/ping", null, cancellationToken).ConfigureAwait(false);
            return answer is null || answer.Code == HttpStatusCode.BadRequest
                ? new Found(ConnectedAppState.Unreachable, url)
                : new Found(ConnectedAppState.NoHttps, plain);
        }
        catch (ConnectedAppException ex) when (!isSecure && ex.InnerException is HttpRequestException { HttpRequestError: HttpRequestError.ResponseEnded or HttpRequestError.InvalidResponse })
        {
            return await FindSecureAsync(kind, url, key, cancellationToken).ConfigureAwait(false) ?? new Found(ex.State, url);
        }

        if (reply.Code == HttpStatusCode.BadRequest && !isSecure && await FindSecureAsync(kind, url, key, cancellationToken).ConfigureAwait(false) is { } secure)
        {
            return secure;
        }

        return await RecogniseAsync(kind, reply, key, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Some only speak https and hang up on everything else.
    /// </summary>
    private async Task<Found?> FindSecureAsync(ConnectedAppKind kind, string url, string key, CancellationToken cancellationToken)
    {
        var secure = "https" + url["http".Length..];
        try
        {
            var reply = await GetAsync(secure, GetStatusPath(kind), key, cancellationToken).ConfigureAwait(false);
            return await RecogniseAsync(kind, reply, key, cancellationToken).ConfigureAwait(false);
        }
        catch (ConnectedAppException ex)
        {
            return ex.State == ConnectedAppState.BadCertificate ? new Found(ex.State, secure) : null;
        }
    }

    private async Task<Found> RecogniseAsync(ConnectedAppKind kind, ConnectedAppReply reply, string key, CancellationToken cancellationToken)
    {
        var url = reply.BaseUrl;
        if (ReadIdentity(reply) is { } identity)
        {
            if (!Is(kind, identity.App))
            {
                return new Found(ConnectedAppState.WrongApp, url, App: GetWellKnown(identity.App));
            }

            return kind != ConnectedAppKind.Bazarr && Version.TryParse(identity.Version, out var version) && version.Major < OldestVersion
                ? new Found(ConnectedAppState.TooOld, url, identity.Version)
                : new Found(ConnectedAppState.Connected, url, identity.Version);
        }

        if ((int)reply.Code >= 500)
        {
            return new Found(ConnectedAppState.Error, url);
        }

        // A key of Radarr is wrong at Sonarr too, so first see who refuses it
        var name = await GetNameAsync(url, cancellationToken).ConfigureAwait(false);
        if (reply.IsRefused)
        {
            return name is null || Is(kind, name)
                ? new Found(ConnectedAppState.WrongKey, url)
                : new Found(ConnectedAppState.WrongApp, url, App: name);
        }

        if (Is(kind, name))
        {
            var old = kind == ConnectedAppKind.Bazarr ? null : await TryGetAsync(url, "/api/system/status", key, cancellationToken).ConfigureAwait(false);
            if (old is not null && Parse(old) is JsonObject json && ReadText(json["version"]) is { Length: > 0 } oldVersion)
            {
                return new Found(ConnectedAppState.TooOld, url, oldVersion);
            }

            if (!HasFolder(url))
            {
                return new Found(ConnectedAppState.TooOld, url);
            }

            // They show their page for every address below their own, also when there is something too much in it
            var root = new Uri(url).GetLeftPart(UriPartial.Authority);
            var atRootReply = await TryGetAsync(root, GetStatusPath(kind), key, cancellationToken).ConfigureAwait(false);
            return atRootReply is not null && ReadIdentity(atRootReply) is { } atRoot && Is(kind, atRoot.App)
                ? await RecogniseAsync(kind, atRootReply, key, cancellationToken).ConfigureAwait(false)
                : new Found(ConnectedAppState.WrongApp, url);
        }

        // Behind a proxy it often has a folder of its own, which is easily forgotten
        if (name is null && !HasFolder(url))
        {
            var folder = url + "/" + kind.ToString().ToLowerInvariant();
            var answer = await TryGetAsync(folder, GetStatusPath(kind), key, cancellationToken).ConfigureAwait(false);
            if (answer is not null && ReadIdentity(answer) is { } inFolder && Is(kind, inFolder.App))
            {
                return await RecogniseAsync(kind, answer, key, cancellationToken).ConfigureAwait(false);
            }

            if (answer?.IsRefused == true && Is(kind, await GetNameAsync(folder, cancellationToken).ConfigureAwait(false)))
            {
                return new Found(ConnectedAppState.WrongKey, answer.BaseUrl);
            }
        }

        return new Found(ConnectedAppState.WrongApp, url, App: name);
    }

    /// <summary>
    /// Every one of them says its name in the title of its page, also to those who are not signed in.
    /// </summary>
    private async Task<string?> GetNameAsync(string url, CancellationToken cancellationToken)
    {
        foreach (var page in new[] { "/login", "/" })
        {
            var reply = await TryGetAsync(url, page, null, cancellationToken).ConfigureAwait(false);
            if (reply is not null && TitleRegex().Match(reply.Text) is { Success: true } title && GetWellKnown(title.Groups[1].Value) is { } name)
            {
                return name;
            }
        }

        return null;
    }

    private async Task<ConnectedAppCheck> ReadArrAsync(ConnectedAppKind kind, Found found, string key, CancellationToken cancellationToken)
    {
        async Task<List<JsonObject>> ListAsync(string what)
        {
            var reply = await GetAsync(found.Url, "/api/v3/" + what, key, cancellationToken, _detailTimeout).ConfigureAwait(false);
            return (Parse(reply) as JsonArray ?? throw new ConnectedAppException(ConnectedAppState.Error, "No list")).OfType<JsonObject>().ToList();
        }

        var qualitiesTask = ListAsync("qualityprofile");
        var foldersTask = ListAsync("rootfolder");
        var indexersTask = ListAsync("indexer");
        var downloadersTask = ListAsync("downloadclient");
        await Task.WhenAll(qualitiesTask, foldersTask, indexersTask, downloadersTask).ConfigureAwait(false);
        var qualities = await qualitiesTask.ConfigureAwait(false);
        var folders = await foldersTask.ConfigureAwait(false);

        // What it found out itself about others can be hours old, so it looks again before anybody is worried
        var troubles = GetTroubles(await ListAsync("health").ConfigureAwait(false));
        if (troubles.Count > 0)
        {
            await LookAgainAsync(found.Url, key, cancellationToken).ConfigureAwait(false);
            troubles = GetTroubles(await ListAsync("health").ConfigureAwait(false));
        }

        List<ConnectedAppProblem> problems = [];
        if (folders.Count == 0)
        {
            problems.Add(ConnectedAppProblem.NoFolder);
        }
        else if (folders.All(i => i["accessible"] is not null && !ReadBool(i["accessible"])))
        {
            problems.Add(ConnectedAppProblem.FolderNotOpen);
        }

        if (qualities.Count == 0)
        {
            problems.Add(ConnectedAppProblem.NoQuality);
        }

        if (!(await indexersTask.ConfigureAwait(false)).Any(i => ReadBool(i["enableAutomaticSearch"])))
        {
            problems.Add(ConnectedAppProblem.NoIndexer);
            troubles.Remove(ConnectedAppProblem.IndexersNotAnswering);
        }

        if (!(await downloadersTask.ConfigureAwait(false)).Any(i => ReadBool(i["enable"])))
        {
            problems.Add(ConnectedAppProblem.NoDownloader);
            troubles.Remove(ConnectedAppProblem.DownloaderNotAnswering);
        }

        problems.AddRange(troubles);
        return new ConnectedAppCheck(
            ConnectedAppState.Connected,
            found.Version,
            qualities.Select(i => new ConnectedAppProfile(ReadInt(i["id"]), ReadText(i["name"]) ?? string.Empty)).ToList(),
            folders.Select(i => ReadText(i["path"])).OfType<string>().ToList())
        {
            Problems = problems
        };
    }

    private static List<ConnectedAppProblem> GetTroubles(IReadOnlyList<JsonObject> health)
    {
        bool Has(string source, bool onlyErrors) => health.Any(i => ReadText(i["source"]) == source && (!onlyErrors || ReadText(i["type"]) == "error"));

        List<ConnectedAppProblem> troubles = [];
        if (Has("IndexerStatusCheck", true) || Has("IndexerLongTermStatusCheck", true))
        {
            troubles.Add(ConnectedAppProblem.IndexersNotAnswering);
        }

        if (Has("DownloadClientCheck", true) || Has("DownloadClientStatusCheck", true))
        {
            troubles.Add(ConnectedAppProblem.DownloaderNotAnswering);
        }

        if (Has("RemotePathMappingCheck", false))
        {
            troubles.Add(ConnectedAppProblem.DownloadsNotVisible);
        }

        return troubles;
    }

    private async Task LookAgainAsync(string url, string key, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await _client.SendAsync(HttpMethod.Post, url, "/api/v3/command", key, new JsonObject { ["name"] = "CheckHealth" }, _timeout, ConnectedAppClient.SmallAnswer, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < 16 && Parse(reply) is JsonObject command && ReadText(command["status"]) is "queued" or "started"; i++)
            {
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                reply = await GetAsync(url, string.Create(CultureInfo.InvariantCulture, $"/api/v3/command/{ReadInt(command["id"])}"), key, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (ConnectedAppException)
        {
            // Then what it knew before has to do
        }
    }

    private async Task<ConnectedAppCheck> ReadBazarrAsync(Found found, string key, CancellationToken cancellationToken)
    {
        // Subtitles are followed through its list of jobs, which older ones don't have. They answer everything unknown with their page
        if (Parse(await GetAsync(found.Url, "/api/system/jobs", key, cancellationToken).ConfigureAwait(false)) is not JsonObject)
        {
            return new ConnectedAppCheck(ConnectedAppState.TooOld, found.Version);
        }

        var profiles = Parse(await GetAsync(found.Url, "/api/system/languages/profiles", key, cancellationToken).ConfigureAwait(false)) as JsonArray ?? [];
        var languages = profiles.OfType<JsonObject>().Select(i => new ConnectedAppLanguages(
            ReadInt(i["profileId"]),
            ReadText(i["name"]) ?? string.Empty,
            (i["items"] as JsonArray ?? []).OfType<JsonObject>().Select(item => ReadText(item["language"])).OfType<string>().Distinct().ToList())).ToList();

        List<ConnectedAppProblem> problems = [];
        if (languages.Count == 0)
        {
            problems.Add(ConnectedAppProblem.NoLanguages);
        }

        // All of its settings come at once, passwords too. Only these four are read, and nothing is kept
        if (Parse(await GetAsync(found.Url, "/api/system/settings", key, cancellationToken).ConfigureAwait(false))?["general"] is JsonObject general)
        {
            if (general["enabled_providers"] is JsonArray { Count: 0 })
            {
                problems.Add(ConnectedAppProblem.NoSubtitleSources);
            }

            if (general["use_radarr"] is not null && !ReadBool(general["use_radarr"]))
            {
                problems.Add(ConnectedAppProblem.BazarrWithoutRadarr);
            }

            if (general["use_sonarr"] is not null && !ReadBool(general["use_sonarr"]))
            {
                problems.Add(ConnectedAppProblem.BazarrWithoutSonarr);
            }
        }

        return new ConnectedAppCheck(ConnectedAppState.Connected, found.Version) { LanguageProfiles = languages, Problems = problems };
    }

    private sealed record Found(ConnectedAppState State, string Url, string? Version = null, string? App = null);
}
