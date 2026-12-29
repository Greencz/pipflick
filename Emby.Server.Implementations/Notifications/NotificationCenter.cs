using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.Session;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// Keeps what people should hear about in the database, tells open apps, and passes it on to the devices.
/// </summary>
public sealed class NotificationCenter : BackgroundService, INotifications
{
    /// <summary>
    /// How many notifications are kept for one person.
    /// </summary>
    internal const int MaxKept = 200;

    private const int MaxAtOnce = 100;
    private const int MaxTextLength = 200;

    private static readonly TimeSpan _keepReadFor = TimeSpan.FromDays(30);
    private static readonly TimeSpan _keepUnreadFor = TimeSpan.FromDays(90);

    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IUserManager _userManager;
    private readonly ISessionManager _sessionManager;
    private readonly PushOutbox _outbox;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationCenter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationCenter"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="outbox">What waits to be sent to the devices.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public NotificationCenter(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        IUserManager userManager,
        ISessionManager sessionManager,
        PushOutbox outbox,
        TimeProvider timeProvider,
        ILogger<NotificationCenter> logger)
    {
        _dbProvider = dbProvider;
        _userManager = userManager;
        _sessionManager = sessionManager;
        _outbox = outbox;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;

    /// <inheritdoc />
    public void Add(NotificationDraft draft) => _work.Writer.TryWrite(() => AddAsync(draft));

    /// <inheritdoc />
    public void Withdraw(string topic, IReadOnlyCollection<Guid>? userIds = null, bool isGone = false)
        => _work.Writer.TryWrite(() => WithdrawAsync(topic, userIds, isGone));

    /// <inheritdoc />
    public void WithdrawFromDevices(string topic) => _work.Writer.TryWrite(() => WithdrawFromDevicesAsync(topic));

    /// <inheritdoc />
    public async Task<NotificationsDto> GetAsync(Guid userId, long? beforeId = null, int limit = 30)
    {
        limit = Math.Clamp(limit, 1, MaxAtOnce);
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var found = await InBell(context, userId)
                .AsNoTracking()
                .Where(i => beforeId == null || i.Id < beforeId)
                .OrderByDescending(i => i.Id)
                .Take(limit + 1)
                .ToListAsync()
                .ConfigureAwait(false);
            return new NotificationsDto(found.Take(limit).Select(ToDto).ToList(), await CountAsync(context, userId).ConfigureAwait(false), found.Count > limit);
        }
    }

    /// <inheritdoc />
    public async Task<NotificationDto?> GetOneAsync(Guid userId, long id)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var found = await Of(context, userId).AsNoTracking().FirstOrDefaultAsync(i => i.Id == id).ConfigureAwait(false);
            return found is null ? null : ToDto(found);
        }
    }

    /// <inheritdoc />
    public async Task MarkReadAsync(Guid userId, IReadOnlyCollection<long>? ids)
    {
        var topics = await ChangeAsync(async context =>
        {
            var unread = await Of(context, userId).Where(i => i.DateRead == null && (ids == null || ids.Contains(i.Id))).ToListAsync().ConfigureAwait(false);
            unread.ForEach(i => i.DateRead = Now);
            return unread.Select(i => i.Topic).ToList();
        }).ConfigureAwait(false);
        if (topics.Count == 0)
        {
            return;
        }

        topics.ForEach(i => _outbox.Drop(userId, NotificationRules.GetTag(i)));
        await TellAsync(userId).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void MarkShown(Guid userId, IReadOnlyCollection<long> ids) => _outbox.MarkShown(userId, ids);

    /// <inheritdoc />
    public async Task<NotificationSettingsDto> GetSettingsAsync(Guid userId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return NotificationRules.Complete(await NotificationRules.ReadAsync(context, userId).ConfigureAwait(false), IsAdministrator(userId));
        }
    }

    /// <inheritdoc />
    public Task SaveSettingsAsync(Guid userId, NotificationSettingsDto settings)
        => ChangeAsync(async context =>
        {
            var json = JsonSerializer.Serialize(NotificationRules.Reduce(settings), NotificationRules.Json);
            if (await context.NotificationSettings.FirstOrDefaultAsync(i => i.UserId.Equals(userId)).ConfigureAwait(false) is { } saved)
            {
                saved.Choices = json;
            }
            else
            {
                context.NotificationSettings.Add(new NotificationSettings { UserId = userId, Choices = json });
            }

            return true;
        });

    /// <inheritdoc />
    public override void Dispose()
    {
        _writeLock.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Does everything that waits. For the tests.
    /// </summary>
    /// <returns>A task.</returns>
    internal async Task CatchUpAsync()
    {
        while (_work.Reader.TryRead(out var work))
        {
            await work().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var work in _work.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not pass on a notification");
            }
        }
    }

    private static IQueryable<UserNotification> Of(JellyfinDbContext context, Guid userId)
        => context.UserNotifications.Where(i => i.UserId.Equals(userId));

    private static IQueryable<UserNotification> InBell(JellyfinDbContext context, Guid userId)
        => Of(context, userId).Where(i => i.IsInBell);

    private static Task<int> CountAsync(JellyfinDbContext context, Guid userId)
        => InBell(context, userId).CountAsync(i => i.DateRead == null);

    private static NotificationDetails ReadDetails(UserNotification notification)
        => NotificationRules.Parse<NotificationDetails>(notification.Details) ?? new NotificationDetails();

    private static string? Shorten(string? text) => text?.Length > MaxTextLength ? text[..(MaxTextLength - 1)] + "…" : text;

    private async Task AddAsync(NotificationDraft draft)
    {
        foreach (var userId in draft.UserIds.Distinct().Where(i => draft.ActorId is not { } actorId || !i.Equals(actorId)))
        {
            if (_userManager.GetUserById(userId) is not { } user
                || user.HasPermission(PermissionKind.IsDisabled)
                || (NotificationRules.IsForAdministrators(draft.Kind) && !user.HasPermission(PermissionKind.IsAdministrator)))
            {
                continue;
            }

            try
            {
                await AddAsync(draft, userId).ConfigureAwait(false);
            }
            catch (DbUpdateException ex)
            {
                // Somebody can be deleted at the same moment. The others should still hear about it.
                _logger.LogWarning(ex, "Could not save a notification for {UserId}", userId);
            }
        }
    }

    private async Task AddAsync(NotificationDraft draft, Guid userId)
    {
        NotificationChoice choice = new(draft.Kind, false, false);
        var added = await ChangeAsync(async context =>
        {
            var settings = NotificationRules.Complete(await NotificationRules.ReadAsync(context, userId).ConfigureAwait(false), true);
            choice = settings.Choices.First(i => i.Kind == draft.Kind);
            if (!choice.Bell && !choice.Phone)
            {
                return null;
            }

            var before = await Of(context, userId).Where(i => i.Topic == draft.Topic && i.DateRead == null).ToListAsync().ConfigureAwait(false);
            var details = draft.Details with
            {
                Title = Shorten(draft.Details.Title),
                Place = Shorten(draft.Details.Place),
                Text = Shorten(draft.Details.Text),
                Count = draft.Details.Count + (draft.AddsUp ? before.Sum(i => ReadDetails(i).Count) : 0)
            };
            context.UserNotifications.RemoveRange(before);

            var notification = new UserNotification
            {
                UserId = userId,
                Kind = draft.Kind,
                Event = draft.Event,
                Topic = draft.Topic,
                ActorId = draft.ActorId,
                Details = JsonSerializer.Serialize(details, NotificationRules.Json),
                IsInBell = choice.Bell,
                DateCreated = Now
            };
            context.UserNotifications.Add(notification);
            return notification;
        }).ConfigureAwait(false);
        if (added is null)
        {
            return;
        }

        await TidyAsync(userId).ConfigureAwait(false);
        var dto = ToDto(added);
        if (choice.Bell)
        {
            await TellAsync(userId, dto).ConfigureAwait(false);
        }

        if (choice.Phone)
        {
            // An open app gets a moment to say that it showed it
            _outbox.Put(userId, dto, choice.Bell, choice.Bell && HasOpenApp(userId), draft.IsExpected);
        }
    }

    private async Task WithdrawAsync(string topic, IReadOnlyCollection<Guid>? userIds, bool isGone)
    {
        var people = await ChangeAsync(async context =>
        {
            var about = await context.UserNotifications
                // What is gone leads nowhere, so it goes from the list even if it was read
                .Where(i => i.Topic == topic && (isGone || i.DateRead == null) && (userIds == null || userIds.Contains(i.UserId)))
                .ToListAsync()
                .ConfigureAwait(false);
            if (isGone)
            {
                context.UserNotifications.RemoveRange(about);
            }
            else
            {
                about.ForEach(i => i.DateRead = Now);
            }

            return about.Select(i => i.UserId).Distinct().ToList();
        }).ConfigureAwait(false);

        foreach (var userId in people)
        {
            _outbox.TakeBack(userId, NotificationRules.GetTag(topic));
            await TellAsync(userId).ConfigureAwait(false);
        }
    }

    private async Task WithdrawFromDevicesAsync(string topic)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var people = await context.UserNotifications
                .Where(i => i.Topic == topic && i.DateRead == null)
                .Select(i => i.UserId)
                .Distinct()
                .ToListAsync()
                .ConfigureAwait(false);
            people.ForEach(i => _outbox.TakeBack(i, NotificationRules.GetTag(topic)));
        }
    }

    private async Task TidyAsync(Guid userId)
    {
        var readBefore = Now - _keepReadFor;
        var createdBefore = Now - _keepUnreadFor;
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var last = await Of(context, userId).OrderByDescending(i => i.Id).Skip(MaxKept).Select(i => i.Id).FirstOrDefaultAsync().ConfigureAwait(false);
            await Of(context, userId)
                .Where(i => i.Id <= last || i.DateRead < readBefore || i.DateCreated < createdBefore)
                .ExecuteDeleteAsync()
                .ConfigureAwait(false);
        }
    }

    private async Task<T> ChangeAsync<T>(Func<JellyfinDbContext, Task<T>> change)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var result = await change(context).ConfigureAwait(false);
                await context.SaveChangesAsync().ConfigureAwait(false);
                return result;
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Brings the bell up to date in every open app of a person.
    /// </summary>
    private async Task TellAsync(Guid userId, NotificationDto? added = null)
    {
        int count;
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            count = await CountAsync(context, userId).ConfigureAwait(false);
        }

        await _sessionManager.SendMessageToUserSessions([userId], SessionMessageType.Notifications, new NotificationUpdate(count, added), CancellationToken.None).ConfigureAwait(false);
    }

    private bool HasOpenApp(Guid userId)
        => _sessionManager.Sessions.Any(i => i.ContainsUser(userId) && i.SessionControllers.Any(controller => controller.IsSessionActive));

    private bool IsAdministrator(Guid userId) => _userManager.GetUserById(userId)?.HasPermission(PermissionKind.IsAdministrator) == true;

    private NotificationDto ToDto(UserNotification notification)
        => new(
            notification.Id,
            notification.Kind,
            notification.Event,
            notification.ActorId is { } actorId ? _userManager.GetUserById(actorId)?.Username : null,
            ReadDetails(notification),
            DateTime.SpecifyKind(notification.DateCreated, DateTimeKind.Utc),
            notification.DateRead is not null,
            NotificationRules.GetTag(notification.Topic));
}
