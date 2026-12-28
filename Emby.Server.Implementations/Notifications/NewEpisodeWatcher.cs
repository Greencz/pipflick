using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// Notices new episodes and tells those who watch the series.
/// </summary>
public sealed class NewEpisodeWatcher : BackgroundService
{
    /// <summary>
    /// A whole season arrives file by file. One message is enough.
    /// </summary>
    internal static readonly TimeSpan CollectFor = TimeSpan.FromSeconds(60);

    /// <summary>
    /// A better file takes the place of an old one. That is no new episode.
    /// </summary>
    private static readonly TimeSpan _rememberRemovedFor = TimeSpan.FromDays(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, (HashSet<Guid> Episodes, DateTimeOffset Due)> _waiting = [];
    private readonly Dictionary<(Guid SeriesId, int? Season, int? Number), DateTimeOffset> _removed = [];

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly INotifications _notifications;
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NewEpisodeWatcher> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="NewEpisodeWatcher"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userDataManager">What people watched.</param>
    /// <param name="notifications">What people should hear about.</param>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public NewEpisodeWatcher(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        INotifications notifications,
        IDbContextFactory<JellyfinDbContext> dbProvider,
        TimeProvider timeProvider,
        ILogger<NewEpisodeWatcher> logger)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
        _notifications = notifications;
        _dbProvider = dbProvider;
        _timeProvider = timeProvider;
        _logger = logger;
        _libraryManager.ItemAdded += OnAdded;
        _libraryManager.ItemRemoved += OnRemoved;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _libraryManager.ItemAdded -= OnAdded;
        _libraryManager.ItemRemoved -= OnRemoved;
        base.Dispose();
    }

    /// <summary>
    /// Tells people about the series that are complete for now. Internal for the tests.
    /// </summary>
    /// <returns>A task.</returns>
    internal async Task TellDueAsync()
    {
        List<(Guid SeriesId, HashSet<Guid> Episodes)> due;
        lock (_lock)
        {
            var now = _timeProvider.GetUtcNow();
            due = _waiting.Where(i => i.Value.Due <= now).Select(i => (i.Key, i.Value.Episodes)).ToList();
            due.ForEach(i => _waiting.Remove(i.SeriesId));
            foreach (var old in _removed.Where(i => i.Value + _rememberRemovedFor < now).Select(i => i.Key).ToList())
            {
                _removed.Remove(old);
            }
        }

        foreach (var (seriesId, episodes) in due)
        {
            try
            {
                await TellAsync(seriesId, episodes).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not tell people about new episodes of {SeriesId}", seriesId);
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), _timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            await TellDueAsync().ConfigureAwait(false);
        }
    }

    private void OnAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Episode { IsVirtualItem: false } episode)
        {
            return;
        }

        var seriesId = GetSeriesId(episode);
        if (seriesId.Equals(Guid.Empty))
        {
            return;
        }

        lock (_lock)
        {
            var episodes = _waiting.TryGetValue(seriesId, out var before) ? before.Episodes : [];
            episodes.Add(episode.Id);
            _waiting[seriesId] = (episodes, _timeProvider.GetUtcNow() + CollectFor);
        }
    }

    private void OnRemoved(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Episode { IsVirtualItem: false } episode)
        {
            lock (_lock)
            {
                _removed[(GetSeriesId(episode), episode.ParentIndexNumber, episode.IndexNumber)] = _timeProvider.GetUtcNow();
            }
        }
    }

    private static Guid GetSeriesId(Episode episode) => episode.SeriesId.Equals(Guid.Empty) ? episode.FindSeriesId() : episode.SeriesId;

    private async Task TellAsync(Guid seriesId, HashSet<Guid> ids)
    {
        if (_libraryManager.GetItemById(seriesId) is not Series series)
        {
            return;
        }

        // By now their names and numbers are known
        var added = ids.Select(_libraryManager.GetItemById).OfType<Episode>().Where(i => !WasThere(seriesId, i)).ToList();
        if (added.Count == 0)
        {
            return;
        }

        var requests = await GetRequestsAsync(series).ConfigureAwait(false);
        foreach (var user in _userManager.GetUsers().Where(i => !i.HasPermission(PermissionKind.IsDisabled)))
        {
            // Whoever still waits for a request hears about that instead
            var mine = requests.Where(i => i.UserId.Equals(user.Id)).ToList();
            if (mine.Any(i => i.DateArrived is null) || !(mine.Any(i => i.WantsNewEpisodes) || IsWatching(user, series)))
            {
                continue;
            }

            var news = added
                .Where(i => i.IsVisible(user) && _userDataManager.GetUserData(user, i) is not { Played: true })
                .OrderBy(i => i.ParentIndexNumber)
                .ThenBy(i => i.IndexNumber)
                .ToList();
            if (news.Count == 0)
            {
                continue;
            }

            _notifications.Add(new NotificationDraft
            {
                Kind = NotificationKind.NewEpisode,
                Event = NotificationEvent.NewEpisodes,
                UserIds = [user.Id],
                Topic = NotificationTopics.Episodes(seriesId),
                AddsUp = true,
                Details = new NotificationDetails
                {
                    Title = series.Name,
                    TargetId = news[0].Id,
                    ParentId = seriesId,
                    Count = news.Count,
                    Season = news[0].ParentIndexNumber,
                    Episode = news[0].IndexNumber
                }
            });
        }
    }

    private bool WasThere(Guid seriesId, Episode episode)
    {
        lock (_lock)
        {
            return _removed.ContainsKey((seriesId, episode.ParentIndexNumber, episode.IndexNumber));
        }
    }

    private bool IsWatching(User user, Series series)
        => series.IsVisible(user)
            && (_userDataManager.GetUserData(user, series)?.IsFavorite == true
                || _libraryManager.GetItemList(new InternalItemsQuery(user)
                {
                    AncestorIds = [series.Id],
                    IncludeItemTypes = [BaseItemKind.Episode],
                    IsPlayed = true,
                    Limit = 1
                }).Count > 0);

    private async Task<IReadOnlyList<MediaRequest>> GetRequestsAsync(Series series)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var number = int.TryParse(series.GetProviderId(MetadataProvider.Tvdb), out var found) ? found : 0;
            return await context.MediaRequests
                .AsNoTracking()
                .Where(i => i.Kind == MediaRequestKind.Series && i.DateDeclined == null && (i.ItemId.Equals(series.Id) || (number != 0 && i.ExternalId == number)))
                .ToListAsync()
                .ConfigureAwait(false);
        }
    }
}
