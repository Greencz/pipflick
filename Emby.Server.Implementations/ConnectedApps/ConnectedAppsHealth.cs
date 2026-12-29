using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Looks at the saved apps the way a careful friend would: does it answer, is it set up, and does it see the same files.
/// </summary>
public class ConnectedAppsHealth : IConnectedAppsHealth
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(20);

    private readonly IConnectedApps _apps;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<ConnectedAppsHealth> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectedAppsHealth"/> class.
    /// </summary>
    /// <param name="apps">The connected apps.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="logger">The logger.</param>
    public ConnectedAppsHealth(IConnectedApps apps, ILibraryManager libraryManager, ILogger<ConnectedAppsHealth> logger)
    {
        _apps = apps;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ConnectedAppHealth> LookAsync(ConnectedAppKind kind, CancellationToken cancellationToken)
    {
        if (!_apps.IsSet(kind))
        {
            return new ConnectedAppHealth(kind, new ConnectedAppCheck(ConnectedAppState.NotSet), []);
        }

        var app = _apps.Options.Get(kind);
        var check = await _apps.CheckAsync(kind, app.Url, app.ApiKey, cancellationToken).ConfigureAwait(false);
        if (check.State != ConnectedAppState.Connected)
        {
            return new ConnectedAppHealth(kind, check, []);
        }

        check = check with { Problems = [.. check.Problems, .. GetChoicesThatAreGone(app, check)] };
        ConnectedAppKind[] sources = kind == ConnectedAppKind.Bazarr
            ? [.. new[] { ConnectedAppKind.Radarr, ConnectedAppKind.Sonarr }.Where(_apps.IsSet)]
            : [kind];
        var folders = await Task.WhenAll(sources.Select(source => CompareAsync(source, kind, cancellationToken))).ConfigureAwait(false);
        return new ConnectedAppHealth(kind, check, folders.OfType<ConnectedAppFolder>().ToList());
    }

    private static IEnumerable<ConnectedAppProblem> GetChoicesThatAreGone(ConnectedAppOptions app, ConnectedAppCheck check)
    {
        if (check.RootFolders is { Count: > 0 } folders && !string.IsNullOrEmpty(app.RootFolder) && !folders.Any(i => FolderComparer.IsSame(i, app.RootFolder)))
        {
            yield return ConnectedAppProblem.ChosenFolderGone;
        }

        if (check.QualityProfiles is { Count: > 0 } qualities && app.QualityProfileId is { } quality && qualities.All(i => i.Id != quality))
        {
            yield return ConnectedAppProblem.ChosenQualityGone;
        }

        if (check.LanguageProfiles is { Count: > 0 } languages && app.LanguageProfileId is { } language && languages.All(i => i.Id != language))
        {
            yield return ConnectedAppProblem.ChosenLanguagesGone;
        }
    }

    private static FolderList? ListOurs(string folder)
    {
        try
        {
            var directory = new DirectoryInfo(folder);
            return directory.Exists
                ? new FolderList(
                    directory.EnumerateDirectories().Select(i => i.Name).ToList(),
                    directory.EnumerateFiles().ToDictionary(i => i.Name, i => i.Exists ? i.Length : 0, StringComparer.Ordinal))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long? GetOurFreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(folder).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Compares the folder new films or series go to, as Radarr or Sonarr sees it, with what this server or Bazarr sees.
    /// </summary>
    private async Task<ConnectedAppFolder?> CompareAsync(ConnectedAppKind source, ConnectedAppKind viewer, CancellationToken cancellationToken)
    {
        string? folder = null;
        try
        {
            var all = (await _apps.SendAsync<JsonArray>(source, HttpMethod.Get, "/api/v3/rootfolder", null, _timeout, cancellationToken).ConfigureAwait(false) ?? []).OfType<JsonObject>().ToList();
            var chosen = _apps.Options.Get(source).RootFolder;
            var root = all.Find(i => i["path"]?.ToString() is { } path && !string.IsNullOrEmpty(chosen) && FolderComparer.IsSame(path, chosen)) ?? all.FirstOrDefault();
            folder = root?["path"]?.ToString();
            if (string.IsNullOrEmpty(folder))
            {
                return null;
            }

            if (viewer == ConnectedAppKind.Bazarr)
            {
                return await CompareWithBazarrAsync(source, folder, cancellationToken).ConfigureAwait(false);
            }

            var freeSpace = root!["freeSpace"] is JsonValue value && value.TryGetValue<long>(out var bytes) ? bytes : (long?)null;
            var comparer = new FolderComparer(path => ListTheirsAsync(source, path, cancellationToken), ListOurs, GetOurFreeSpace);

            // Apart from the request, because a drive in the network that went away can hold the thread for minutes
            return await Task.Run(() => comparer.CompareAsync(source, folder, freeSpace, GetLibraries(source)), cancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(40), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ConnectedAppException or TimeoutException or IOException or InvalidOperationException)
        {
            _logger.LogWarning("The folders of {App} could not be compared: {Problem}", source, ex.Message);
            return new ConnectedAppFolder(source, folder ?? string.Empty, ConnectedFolderMatch.NotChecked);
        }
    }

    private async Task<FolderList> ListTheirsAsync(ConnectedAppKind source, string folder, CancellationToken cancellationToken)
    {
        // Without the slash at the end they list what is next to it
        var path = "/api/v3/filesystem?includeFiles=true&path=" + Uri.EscapeDataString(FolderComparer.Join(folder, string.Empty));
        var answer = await _apps.SendAsync<JsonObject>(source, HttpMethod.Get, path, null, _timeout, cancellationToken).ConfigureAwait(false);
        var files = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var file in (answer?["files"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (file["name"]?.ToString() is { } name)
            {
                files[name] = file["size"] is JsonValue value && value.TryGetValue<long>(out var size) ? size : 0;
            }
        }

        return new FolderList((answer?["directories"] as JsonArray ?? []).OfType<JsonObject>().Select(i => i["name"]?.ToString()).OfType<string>().ToList(), files);
    }

    private List<(string Name, string Folder)> GetLibraries(ConnectedAppKind source)
    {
        var type = source == ConnectedAppKind.Radarr ? CollectionTypeOptions.movies : CollectionTypeOptions.tvshows;
        return _libraryManager.GetVirtualFolders()
            .Where(i => i.CollectionType is null || i.CollectionType == type || i.CollectionType == CollectionTypeOptions.mixed)
            .SelectMany(i => i.Locations.Select(folder => (i.Name, folder)))
            .ToList();
    }

    /// <summary>
    /// Bazarr can be told that a folder has another address for it. It only lists folders, so there is no file to prove it with.
    /// </summary>
    private async Task<ConnectedAppFolder> CompareWithBazarrAsync(ConnectedAppKind source, string folder, CancellationToken cancellationToken)
    {
        var settings = await _apps.SendAsync<JsonObject>(ConnectedAppKind.Bazarr, HttpMethod.Get, "/api/system/settings", null, _timeout, cancellationToken).ConfigureAwait(false);
        var mapped = Map(folder, settings?["general"]?[source == ConnectedAppKind.Radarr ? "path_mappings_movie" : "path_mappings"] as JsonArray);
        var their = FolderComparer.Clean(await ListTheirsAsync(source, folder, cancellationToken).ConfigureAwait(false)).Folders;
        var listed = await _apps.SendAsync<JsonNode>(ConnectedAppKind.Bazarr, HttpMethod.Get, "/api/files?path=" + Uri.EscapeDataString(mapped), null, _timeout, cancellationToken).ConfigureAwait(false);
        var seen = (listed as JsonArray ?? []).OfType<JsonObject>().Select(i => i["name"]?.ToString()).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var shared = their.Count(seen.Contains);
        var match = (their.Count, shared) switch
        {
            (0, _) => ConnectedFolderMatch.Unproven,
            (_, > 0) => ConnectedFolderMatch.Likely,
            _ => seen.Count > 0 ? ConnectedFolderMatch.Different : ConnectedFolderMatch.NotSeen
        };
        return new ConnectedAppFolder(source, folder, match) { OtherFolder = mapped, SharedCount = shared, TotalCount = their.Count };
    }

    /// <summary>
    /// Translates an address the way Bazarr does: the first rule that fits.
    /// </summary>
    internal static string Map(string folder, JsonArray? rules)
    {
        foreach (var rule in (rules ?? []).OfType<JsonArray>().Where(i => i.Count == 2))
        {
            var from = rule[0]?.ToString().TrimEnd('/', '\\');
            var to = rule[1]?.ToString().TrimEnd('/', '\\');
            if (!string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(to) && (FolderComparer.IsSame(folder, from) || folder.StartsWith(from + '/', StringComparison.Ordinal) || folder.StartsWith(from + '\\', StringComparison.Ordinal)))
            {
                return to + folder[from.Length..];
            }
        }

        return folder;
    }
}
