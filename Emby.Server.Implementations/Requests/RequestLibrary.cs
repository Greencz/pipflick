using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Looks for what people ask for in the library.
/// </summary>
internal sealed class RequestLibrary
{
    private static readonly TimeSpan _pointOutEvery = TimeSpan.FromMinutes(15);

    // Looking through a big library can take a few minutes
    private static readonly TimeSpan _isLateAfter = TimeSpan.FromMinutes(10);

    private readonly ILibraryManager _libraryManager;
    private readonly ILibraryMonitor _libraryMonitor;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _pointedOut = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _awaited = new(StringComparer.Ordinal);

    public RequestLibrary(ILibraryManager libraryManager, ILibraryMonitor libraryMonitor, TimeProvider timeProvider, ILogger logger)
    {
        _timeProvider = timeProvider;
        _libraryManager = libraryManager;
        _libraryMonitor = libraryMonitor;
        _logger = logger;
    }

    // Gets the languages of the subtitles somebody added to a film, which are not in the film itself.
    public static IReadOnlyList<string> GetAddedSubtitles(BaseItem item)
        => item is Video && BaseItem.MediaSourceManager is { } sources
            ? sources.GetMediaStreams(item.Id).Where(i => i is { Type: MediaStreamType.Subtitle, IsExternal: true } && !string.IsNullOrEmpty(i.Language)).Select(i => i.Language).ToList()
            : [];

    public bool CanSee(Guid itemId, Guid userId) => _libraryManager.GetItemById<BaseItem>(itemId, userId) is not null;

    public BaseItem? Find(MediaRequestKind kind, int externalId) => Find([FoundMedia.Of(kind, externalId)]).Values.FirstOrDefault();

    public IReadOnlyDictionary<(MediaRequestKind Kind, int ExternalId), Guid> Find(IReadOnlyList<(MediaRequestKind Kind, int ExternalId)> titles)
        => Find(titles.Select(i => FoundMedia.Of(i.Kind, i.ExternalId)).ToList()).ToDictionary(i => (i.Key.Kind, i.Key.ExternalId), i => i.Value.Id);

    public IReadOnlyDictionary<FoundMedia, BaseItem> Find(IReadOnlyList<FoundMedia> found)
    {
        var result = new Dictionary<FoundMedia, BaseItem>();
        foreach (var kind in found.GroupBy(i => i.Kind))
        {
            var ids = kind
                .SelectMany(i => i.ProviderIds)
                .GroupBy(i => i.Key, i => i.Value, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(i => i.Key, i => i.Distinct().ToArray(), StringComparer.OrdinalIgnoreCase);
            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [kind.Key == MediaRequestKind.Movie ? BaseItemKind.Movie : BaseItemKind.Series],
                HasAnyProviderIds = ids,
                Recursive = true,
                DtoOptions = new DtoOptions(false) { Fields = [ItemFields.ProviderIds] }
            });
            foreach (var media in kind)
            {
                var item = items.FirstOrDefault(i => media.ProviderIds.Any(id => string.Equals(i.GetProviderId(id.Key), id.Value, StringComparison.OrdinalIgnoreCase)));
                if (item is not null)
                {
                    result[media] = item;
                }
            }
        }

        return result;
    }

    // Gets the seasons and numbers of all episodes of a series that have a file.
    public IReadOnlySet<(int Season, int Number)> GetEpisodes(BaseItem series)
        => _libraryManager
            .GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Episode],
                AncestorIds = [series.Id],
                IsVirtualItem = false,
                Recursive = true,
                DtoOptions = new DtoOptions(false)
            })
            .OfType<Episode>()
            .Where(i => i.ParentIndexNumber is not null && i.IndexNumber is not null)
            .SelectMany(i => Enumerable
                .Range(i.IndexNumber!.Value, Math.Clamp((i.IndexNumberEnd ?? i.IndexNumber.Value) - i.IndexNumber.Value, 0, 100) + 1)
                .Select(number => (i.ParentIndexNumber!.Value, number)))
            .ToHashSet();

    /// <summary>
    /// Whether files are there for so long that the library should have them.
    /// </summary>
    /// <param name="folder">The folder as Radarr or Sonarr sees it.</param>
    /// <returns>Whether something is wrong.</returns>
    public bool IsLate(string? folder) => folder is not null && _awaited.TryGetValue(folder, out var since) && _timeProvider.GetUtcNow() - since > _isLateAfter;

    /// <summary>
    /// Gives a folder another chance, or forgets it because everything arrived.
    /// </summary>
    /// <param name="folder">The folder as Radarr or Sonarr sees it.</param>
    public void Forget(string? folder)
    {
        if (folder is not null)
        {
            _awaited.TryRemove(folder, out _);
            _pointedOut.TryRemove(folder, out _);
        }
    }

    /// <summary>
    /// Forgets the folder of something that arrived, so that the next file in there is not taken for an old one.
    /// </summary>
    /// <param name="item">What arrived.</param>
    public void Forget(BaseItem item)
    {
        if (string.IsNullOrEmpty(item.Path))
        {
            return;
        }

        var name = Path.GetFileName(item.ContainingFolderPath);
        foreach (var folder in _awaited.Keys.Where(i => string.Equals(GetName(i), name, StringComparison.Ordinal)))
        {
            Forget(folder);
        }
    }

    /// <summary>
    /// The library notices new files by itself on most systems, but not on every network drive. So it is told.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="folder">The folder as Radarr or Sonarr sees it.</param>
    public void PointOut(MediaRequestKind kind, string? folder)
    {
        if (!string.IsNullOrEmpty(folder))
        {
            _awaited.TryAdd(folder, _timeProvider.GetUtcNow());
        }

        if (string.IsNullOrEmpty(folder) || (_pointedOut.TryGetValue(folder, out var last) && _timeProvider.GetUtcNow() - last < _pointOutEvery))
        {
            return;
        }

        _pointedOut[folder] = _timeProvider.GetUtcNow();

        var name = GetName(folder);
        var type = kind == MediaRequestKind.Movie ? CollectionTypeOptions.movies : CollectionTypeOptions.tvshows;
        var path = _libraryManager.GetVirtualFolders()
            .Where(i => i.CollectionType is null || i.CollectionType == type || i.CollectionType == CollectionTypeOptions.mixed)
            .SelectMany(i => i.Locations)
            .Select(i => Path.Combine(i, name))
            .Prepend(folder)
            .FirstOrDefault(Directory.Exists);
        if (path is null)
        {
            _logger.LogWarning("{App} finished {Folder}, but no library has a folder of that name. Do both look at the same files?", MediaDownloader.AppFor(kind), folder);
            return;
        }

        // The files are complete, so there is nothing to wait for. The monitor looks again after a minute, for what came meanwhile.
        ReadNow(path);
        _libraryMonitor.ReportFileSystemChanged(path);
    }

    // In containers the same folder often has another address, only its name stays the same
    private static string GetName(string folder) => folder.TrimEnd('/', '\\').Split('/', '\\')[^1];

    private void ReadNow(string path)
    {
        for (string? folder = path; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
        {
            if (_libraryManager.FindByPath(folder, true) is { } item)
            {
                if (item is not AggregateFolder)
                {
                    item.ChangedExternally();
                }

                return;
            }
        }
    }
}
