using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// Notices when a group starts watching, and tells those who are not there yet. When everybody stops, it takes the messages back.
/// </summary>
public sealed class GroupStartWatcher : BackgroundService
{
    /// <summary>
    /// A refresh or a short loss of the connection is no end.
    /// </summary>
    internal static readonly TimeSpan EndsAfter = TimeSpan.FromSeconds(45);

    /// <summary>
    /// After a restart of the server people come back to what they were watching. That is no start.
    /// </summary>
    internal static readonly TimeSpan RestartPause = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan _checkInterval = TimeSpan.FromSeconds(10);

    private readonly Channel<WatchGroupSnapshot> _changes = Channel.CreateUnbounded<WatchGroupSnapshot>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>
    /// The groups that watch, and when those that stopped are over.
    /// </summary>
    private readonly Dictionary<Guid, DateTimeOffset?> _groups = [];

    private readonly ISyncPlayManager _syncPlayManager;
    private readonly INotifications _notifications;
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GroupStartWatcher> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="GroupStartWatcher"/> class.
    /// </summary>
    /// <param name="syncPlayManager">The manager of the live groups.</param>
    /// <param name="notifications">What people should hear about.</param>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public GroupStartWatcher(
        ISyncPlayManager syncPlayManager,
        INotifications notifications,
        IDbContextFactory<JellyfinDbContext> dbProvider,
        ILibraryManager libraryManager,
        IUserManager userManager,
        TimeProvider timeProvider,
        ILogger<GroupStartWatcher> logger)
    {
        _syncPlayManager = syncPlayManager;
        _notifications = notifications;
        _dbProvider = dbProvider;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _timeProvider = timeProvider;
        _logger = logger;
        _syncPlayManager.WatchGroupChanged += OnChanged;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _syncPlayManager.WatchGroupChanged -= OnChanged;
        base.Dispose();
    }

    /// <summary>
    /// Remembers what was going on before the server started. Internal for the tests.
    /// </summary>
    /// <returns>A task.</returns>
    internal async Task RememberAsync()
    {
        var now = _timeProvider.GetUtcNow();
        var since = (now - RestartPause).UtcDateTime;
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            foreach (var group in await context.WatchGroups.AsNoTracking().Where(i => i.IsPlaying && i.DateLastActivity > since).Select(i => i.Id).ToListAsync().ConfigureAwait(false))
            {
                _groups.TryAdd(group, now + RestartPause);
            }
        }
    }

    /// <summary>
    /// Looks at what a group does now. Internal for the tests.
    /// </summary>
    /// <param name="snapshot">What it does.</param>
    /// <returns>A task.</returns>
    internal async Task LookAsync(WatchGroupSnapshot snapshot)
    {
        var isWatching = !snapshot.IsIdle && snapshot.Queue.Count > 0 && snapshot.ConnectedUsers.Count > 0;
        if (!isWatching)
        {
            if (_groups.TryGetValue(snapshot.GroupId, out var over) && over is null)
            {
                _groups[snapshot.GroupId] = _timeProvider.GetUtcNow() + EndsAfter;
            }

            return;
        }

        if (_groups.ContainsKey(snapshot.GroupId))
        {
            _groups[snapshot.GroupId] = null;
            return;
        }

        // Something that is only opened, but does not play yet, is no reason to call everybody
        if (snapshot.IsPlaying)
        {
            _groups[snapshot.GroupId] = null;
            await TellAsync(snapshot).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Takes back the messages about groups that are over. Internal for the tests.
    /// </summary>
    internal void Sweep()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var groupId in _groups.Where(i => i.Value <= now).Select(i => i.Key).ToList())
        {
            _groups.Remove(groupId);
            _notifications.WithdrawFromDevices(NotificationTopics.Group(groupId));
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RememberAsync().ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var pause = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                if (_groups.Values.Any(i => i is not null))
                {
                    pause.CancelAfter(_checkInterval);
                }

                await _changes.Reader.WaitToReadAsync(pause.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                // Nothing happened, but a group may be over
            }

            while (_changes.Reader.TryRead(out var snapshot))
            {
                try
                {
                    await LookAsync(snapshot).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Could not tell people that group {GroupId} started", snapshot.GroupId);
                }
            }

            Sweep();
        }
    }

    private void OnChanged(object? sender, WatchGroupSnapshot snapshot) => _changes.Writer.TryWrite(snapshot);

    private async Task TellAsync(WatchGroupSnapshot snapshot)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var group = await context.WatchGroups.AsNoTracking().Include(i => i.Members).Include(i => i.Links).AsSplitQuery().FirstOrDefaultAsync(i => i.Id.Equals(snapshot.GroupId)).ConfigureAwait(false);
            if (group is null)
            {
                return;
            }

            Guid? playing = snapshot.PlayingIndex >= 0 && snapshot.PlayingIndex < snapshot.Queue.Count ? snapshot.Queue[snapshot.PlayingIndex] : null;
            // Only the name of a link. The address can contain a key, and a message lies on a locked phone for everybody to see
            var link = playing is { } linkId ? group.Links.FirstOrDefault(i => i.Id.Equals(linkId)) : null;
            var item = link is null && playing is { } itemId ? _libraryManager.GetItemById(itemId) : null;
            var others = group.Members
                .Where(i => !snapshot.ConnectedUsers.Contains(i.UserId))
                .Where(i => item is null || (_userManager.GetUserById(i.UserId) is { } user && item.IsVisibleStandalone(user)))
                .ToList();
            foreach (var invited in others.GroupBy(i => !i.IsJoined))
            {
                _notifications.Add(new NotificationDraft
                {
                    Kind = NotificationKind.Group,
                    Event = invited.Key ? NotificationEvent.GroupInvited : NotificationEvent.GroupStarted,
                    UserIds = invited.Select(i => i.UserId).ToList(),
                    Topic = NotificationTopics.Group(group.Id),
                    ActorId = snapshot.ConnectedUsers.First(),
                    Details = new NotificationDetails
                    {
                        Title = item is Episode episode ? $"{episode.SeriesName}: {episode.Name}" : item?.Name ?? link?.Title,
                        PictureId = item is Episode { SeriesId: var seriesId } && !seriesId.IsEmpty() ? seriesId : item?.Id,
                        Place = group.Name,
                        TargetId = group.Id
                    }
                });
            }
        }
    }
}
