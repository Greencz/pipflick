using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Extensions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Session;

/// <summary>
/// Records what people watch and for how long, for the statistics.
/// </summary>
public sealed class PlaybackHistoryRecorder : IHostedService
{
    /// <summary>
    /// A shorter look at something is not watching it.
    /// </summary>
    internal static readonly TimeSpan MinPlayed = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Clients report every ten seconds or so. After a longer silence nobody knows whether it was playing.
    /// </summary>
    private static readonly TimeSpan _maxGap = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan _saveInterval = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, Watching> _watching = new();
    private readonly ISessionManager _sessionManager;
    private readonly ISyncPlayManager _syncPlayManager;
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PlaybackHistoryRecorder> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaybackHistoryRecorder"/> class.
    /// </summary>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="syncPlayManager">The manager of the live groups.</param>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public PlaybackHistoryRecorder(
        ISessionManager sessionManager,
        ISyncPlayManager syncPlayManager,
        IDbContextFactory<JellyfinDbContext> dbProvider,
        TimeProvider timeProvider,
        ILogger<PlaybackHistoryRecorder> logger)
    {
        _sessionManager = sessionManager;
        _syncPlayManager = syncPlayManager;
        _dbProvider = dbProvider;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _sessionManager.PlaybackStart += OnProgress;
        _sessionManager.PlaybackProgress += OnProgress;
        _sessionManager.PlaybackStopped += OnStopped;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _sessionManager.PlaybackStart -= OnProgress;
        _sessionManager.PlaybackProgress -= OnProgress;
        _sessionManager.PlaybackStopped -= OnStopped;
        return Task.WhenAll(_watching.Keys.Select(FinishAsync));
    }

    private static (Guid? SeriesId, string Title) Describe(BaseItem item)
        => item is Episode episode
            ? (episode.SeriesId, episode.SeriesName ?? episode.Name ?? string.Empty)
            : (null, item.Name ?? string.Empty);

    private void OnProgress(object? sender, PlaybackProgressEventArgs e)
    {
        if (e.Item is not Video item || e.Session is null || e.Session.UserId.IsEmpty())
        {
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var watching = _watching.GetOrAdd(e.Session.Id, _ => new Watching(item.Id, now));
        if (!watching.ItemId.Equals(item.Id))
        {
            _ = FinishAsync(e.Session.Id);
            watching = _watching.GetOrAdd(e.Session.Id, _ => new Watching(item.Id, now));
        }

        lock (watching)
        {
            watching.Advance(now, e.IsPaused);
            watching.UserId = e.Session.UserId;
            (watching.SeriesId, watching.Title) = Describe(item);
            watching.GroupId ??= _syncPlayManager.GetWatchGroupId(e.Session.Id);

            if (now - watching.LastSaved < _saveInterval)
            {
                return;
            }

            watching.LastSaved = now;
        }

        _ = SaveAsync(watching);
    }

    private void OnStopped(object? sender, PlaybackStopEventArgs e)
    {
        if (e.Session is not null)
        {
            _ = FinishAsync(e.Session.Id);
        }
    }

    private Task FinishAsync(string sessionId)
    {
        if (!_watching.TryRemove(sessionId, out var watching))
        {
            return Task.CompletedTask;
        }

        lock (watching)
        {
            watching.Advance(_timeProvider.GetUtcNow().UtcDateTime, true);
        }

        return SaveAsync(watching);
    }

    private async Task SaveAsync(Watching watching)
    {
        if (watching.Played < MinPlayed)
        {
            return;
        }

        await watching.SaveLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var entry = await context.PlaybackHistory.FindAsync(watching.Id).ConfigureAwait(false);
                if (entry is null)
                {
                    entry = new PlaybackHistory
                    {
                        Id = watching.Id,
                        UserId = watching.UserId,
                        ItemId = watching.ItemId,
                        SeriesId = watching.SeriesId,
                        Title = watching.Title,
                        DateStarted = watching.Started
                    };
                    context.PlaybackHistory.Add(entry);
                }

                entry.GroupId = watching.GroupId;
                entry.PlayedTicks = watching.Played.Ticks;
                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not save that {ItemId} was watched", watching.ItemId);
        }
        finally
        {
            watching.SaveLock.Release();
        }
    }

    private sealed class Watching(Guid itemId, DateTime now)
    {
        private DateTime _last = now;
        private bool _wasPaused = true;

        public Guid Id { get; } = Guid.NewGuid();

        public Guid ItemId { get; } = itemId;

        public DateTime Started { get; } = now;

        public DateTime LastSaved { get; set; } = now;

        public TimeSpan Played { get; private set; }

        public Guid UserId { get; set; }

        public Guid? SeriesId { get; set; }

        public Guid? GroupId { get; set; }

        public string Title { get; set; } = string.Empty;

        public SemaphoreSlim SaveLock { get; } = new(1, 1);

        public void Advance(DateTime time, bool isPaused)
        {
            var gap = time - _last;
            if (!_wasPaused && gap > TimeSpan.Zero && gap < _maxGap)
            {
                Played += gap;
            }

            _last = time;
            _wasPaused = isPaused;
        }
    }
}
