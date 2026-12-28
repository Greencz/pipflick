using System;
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

    private readonly ILibraryManager _libraryManager;
    private readonly ILibraryMonitor _libraryMonitor;
    private readonly ILogger _logger;
    private readonly Dictionary<string, DateTime> _pointedOut = [];

    public RequestLibrary(ILibraryManager libraryManager, ILibraryMonitor libraryMonitor, ILogger logger)
    {
        _libraryManager = libraryManager;
        _libraryMonitor = libraryMonitor;
        _logger = logger;
    }

    public bool CanSee(Guid itemId, Guid userId) => _libraryManager.GetItemById<BaseItem>(itemId, userId) is not null;

    public BaseItem? Find(MediaRequestKind kind, int externalId)
    {
        var provider = (kind == MediaRequestKind.Movie ? MetadataProvider.Tmdb : MetadataProvider.Tvdb).ToString();
        var media = new FoundMedia(kind, externalId, string.Empty, null, null, null, [], true, 0, new Dictionary<string, string> { [provider] = externalId.ToString(CultureInfo.InvariantCulture) });
        return Find([media]).GetValueOrDefault(media);
    }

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
    /// The library notices new files by itself on most systems, but not on every network drive. So it is told.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="folder">The folder as Radarr or Sonarr sees it.</param>
    public void PointOut(MediaRequestKind kind, string? folder)
    {
        if (string.IsNullOrEmpty(folder) || (_pointedOut.TryGetValue(folder, out var last) && DateTime.UtcNow - last < _pointOutEvery))
        {
            return;
        }

        _pointedOut[folder] = DateTime.UtcNow;

        // In containers the same folder often has another address, only its name stays the same
        var name = folder.TrimEnd('/', '\\').Split('/', '\\')[^1];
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

        _libraryMonitor.ReportFileSystemChanged(path);
    }
}
