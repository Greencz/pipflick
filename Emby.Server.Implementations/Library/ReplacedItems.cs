using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Social;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Session;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Library;

/// <summary>
/// A better file is a new item to the library. This takes along everything that pointed at the old one.
/// </summary>
public sealed class ReplacedItems : BackgroundService, IReplacedItems
{
    private static readonly TimeSpan _rememberFor = TimeSpan.FromDays(1);

    private static readonly string[] _providers = [nameof(MetadataProvider.Tmdb), nameof(MetadataProvider.Imdb)];

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, (IReadOnlyList<string> Keys, DateTimeOffset Since)> _gone = [];
    private readonly Dictionary<Guid, Guid> _replaced = [];
    private readonly Channel<(Guid OldId, BaseItem Item, bool IsHere)> _work = Channel.CreateUnbounded<(Guid OldId, BaseItem Item, bool IsHere)>();

    private readonly ILibraryManager _libraryManager;
    private readonly ISavedLists _lists;
    private readonly ISyncPlayManager _syncPlayManager;
    private readonly ISessionManager _sessionManager;
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReplacedItems> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReplacedItems"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="lists">The lists people saved.</param>
    /// <param name="syncPlayManager">The groups that are watching.</param>
    /// <param name="sessionManager">The sessions, where the old one may be open.</param>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public ReplacedItems(
        ILibraryManager libraryManager,
        ISavedLists lists,
        ISyncPlayManager syncPlayManager,
        ISessionManager sessionManager,
        IDbContextFactory<JellyfinDbContext> dbProvider,
        TimeProvider timeProvider,
        ILogger<ReplacedItems> logger)
    {
        _libraryManager = libraryManager;
        _lists = lists;
        _syncPlayManager = syncPlayManager;
        _sessionManager = sessionManager;
        _dbProvider = dbProvider;
        _timeProvider = timeProvider;
        _logger = logger;
        _libraryManager.ItemAdded += OnHere;
        _libraryManager.ItemUpdated += OnHere;
        _libraryManager.ItemRemoved += OnRemoved;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _libraryManager.ItemAdded -= OnHere;
        _libraryManager.ItemUpdated -= OnHere;
        _libraryManager.ItemRemoved -= OnRemoved;
        base.Dispose();
    }

    /// <inheritdoc />
    public (bool IsGone, BaseItem? Item) Find(Guid itemId)
    {
        var id = itemId;
        bool isGone;
        lock (_lock)
        {
            // It can have been replaced more than once
            while (_replaced.TryGetValue(id, out var next))
            {
                id = next;
            }

            isGone = _gone.ContainsKey(id);
        }

        if (isGone)
        {
            return (true, null);
        }

        var item = _libraryManager.GetItemById(id);
        if (!id.Equals(itemId))
        {
            return (true, item);
        }

        // The file is gone already, and the library has not noticed yet
        return (item is Video { IsFileProtocol: true, IsVirtualItem: false, VideoType: VideoType.VideoFile } && !File.Exists(item.Path), null);
    }

    /// <summary>
    /// Does everything that waits now. Internal for the tests.
    /// </summary>
    /// <returns>A task.</returns>
    internal async Task WorkAsync()
    {
        while (_work.Reader.TryRead(out var work))
        {
            try
            {
                var newItem = work.IsHere ? work.Item : FindOther(work.Item);
                if (newItem is not null)
                {
                    await MoveAsync(work.OldId, newItem.Id).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not take along what pointed at {ItemId}", work.OldId);
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await _work.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
        {
            await WorkAsync().ConfigureAwait(false);
        }
    }

    // What makes two files the same film or episode
    private static IReadOnlyList<string> GetKeys(BaseItem item) => item switch
    {
        { IsVirtualItem: true } => [],
        Movie => _providers
            .Select(i => (Provider: i, Id: item.GetProviderId(i)))
            .Where(i => !string.IsNullOrEmpty(i.Id))
            .Select(i => i.Provider + ':' + i.Id)
            .ToList(),
        Episode { ParentIndexNumber: { } season, IndexNumber: { } number } episode when !episode.SeriesId.Equals(Guid.Empty)
            => [string.Create(CultureInfo.InvariantCulture, $"{episode.SeriesId:N}:{season}:{number}")],
        _ => []
    };

    private void OnRemoved(object? sender, ItemChangeEventArgs e)
    {
        var keys = GetKeys(e.Item);
        if (keys.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        lock (_lock)
        {
            foreach (var old in _gone.Where(i => i.Value.Since + _rememberFor < now).Select(i => i.Key).ToList())
            {
                _gone.Remove(old);
            }

            _gone[e.Item.Id] = (keys, now);
        }

        // Often the new file came first
        _work.Writer.TryWrite((e.Item.Id, e.Item, false));
    }

    private void OnHere(object? sender, ItemChangeEventArgs e)
    {
        List<Guid> oldIds;
        lock (_lock)
        {
            if (_gone.Count == 0 || e.Item is not (Movie or Episode))
            {
                return;
            }

            // The very same file is back
            _gone.Remove(e.Item.Id);
            _replaced.Remove(e.Item.Id);
            var keys = GetKeys(e.Item);
            oldIds = _gone.Where(i => i.Value.Keys.Any(keys.Contains)).Select(i => i.Key).ToList();
        }

        oldIds.ForEach(i => _work.Writer.TryWrite((i, e.Item, true)));
    }

    private BaseItem? FindOther(BaseItem old)
    {
        var keys = GetKeys(old);
        var query = new InternalItemsQuery { Recursive = true, IsVirtualItem = false, DtoOptions = new DtoOptions(false) { Fields = [MediaBrowser.Model.Querying.ItemFields.ProviderIds] } };
        if (old is Episode episode)
        {
            query.IncludeItemTypes = [BaseItemKind.Episode];
            query.AncestorIds = [episode.SeriesId];
            query.ParentIndexNumber = episode.ParentIndexNumber;
            query.IndexNumber = episode.IndexNumber;
        }
        else
        {
            query.IncludeItemTypes = [BaseItemKind.Movie];
            query.HasAnyProviderIds = _providers
                .Select(i => (Provider: i, Id: old.GetProviderId(i)))
                .Where(i => !string.IsNullOrEmpty(i.Id))
                .ToDictionary(i => i.Provider, i => new[] { i.Id! });
        }

        return _libraryManager.GetItemList(query).FirstOrDefault(i => !i.Id.Equals(old.Id) && GetKeys(i).Any(keys.Contains));
    }

    private async Task MoveAsync(Guid oldId, Guid newId)
    {
        lock (_lock)
        {
            if (!_gone.Remove(oldId))
            {
                return;
            }

            _replaced.Remove(newId);
            _replaced[oldId] = newId;
        }

        _logger.LogInformation("{NewId} takes the place of {OldId}", newId, oldId);

        // Those who are watching wait for this
        _syncPlayManager.ReplaceItem(oldId, newId);
        await _lists.ReplaceItemAsync(oldId, newId).ConfigureAwait(false);

        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var hidden = context.HiddenTitles.Where(i => i.ItemId.Equals(oldId));
            await hidden.Where(i => context.HiddenTitles.Any(other => other.UserId.Equals(i.UserId) && other.ItemId.Equals(newId))).ExecuteDeleteAsync().ConfigureAwait(false);
            await hidden.ExecuteUpdateAsync(i => i.SetProperty(row => row.ItemId, newId)).ConfigureAwait(false);
            await context.MediaRequests.Where(i => i.ItemId.Equals(oldId)).ExecuteUpdateAsync(i => i.SetProperty(row => row.ItemId, newId)).ConfigureAwait(false);
            await context.PlaybackHistory.Where(i => i.ItemId.Equals(oldId)).ExecuteUpdateAsync(i => i.SetProperty(row => row.ItemId, newId)).ConfigureAwait(false);
            await context.WatchPlans.Where(i => i.ItemId.Equals(oldId)).ExecuteUpdateAsync(i => i.SetProperty(row => row.ItemId, newId)).ConfigureAwait(false);
            await context.WatchGroupSuggestions.Where(i => i.ItemId.Equals(oldId)).ExecuteUpdateAsync(i => i.SetProperty(row => row.ItemId, newId)).ConfigureAwait(false);

            // Messages lead to the film
            var (oldText, newText) = (oldId.ToString(), newId.ToString());
            await context.UserNotifications
                .Where(i => i.Details.Contains(oldText))
                .ExecuteUpdateAsync(i => i.SetProperty(row => row.Details, row => row.Details.Replace(oldText, newText)))
                .ConfigureAwait(false);

            // Groups nobody is in at the moment
            foreach (var group in (await context.WatchGroups.ToListAsync().ConfigureAwait(false)).Where(i => i.Queue.Contains(oldId)))
            {
                group.Queue = group.Queue.Select(i => i.Equals(oldId) ? newId : i).ToList();
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        // The usual message about the library comes half a minute later. That is long for whoever is watching.
        var people = _sessionManager.Sessions.Select(i => i.UserId).Where(i => !i.Equals(Guid.Empty)).Distinct().ToList();
        var change = new LibraryUpdateInfo { ItemsRemoved = [oldId.ToString("N", CultureInfo.InvariantCulture)] };
        await _sessionManager.SendMessageToUserSessions(people, SessionMessageType.LibraryChanged, change, CancellationToken.None).ConfigureAwait(false);
    }
}
