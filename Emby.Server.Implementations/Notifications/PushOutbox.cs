using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// What waits to be sent to the devices of people. It waits so that nothing is sent that an open app showed already,
/// and so that several chat messages become one.
/// </summary>
public sealed class PushOutbox : BackgroundService
{
    /// <summary>
    /// How long an open app has to say that it showed something.
    /// </summary>
    internal static readonly TimeSpan OpenAppPause = TimeSpan.FromSeconds(5);

    /// <summary>
    /// An invitation is mostly followed by a film at once. One message is enough.
    /// </summary>
    internal static readonly TimeSpan InvitationPause = TimeSpan.FromSeconds(8);

    /// <summary>
    /// How much time there is between two messages about the same chat.
    /// </summary>
    internal static readonly TimeSpan ChatPause = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan _rememberFor = TimeSpan.FromHours(12);

    private readonly Lock _lock = new();
    private readonly Dictionary<(Guid UserId, string Tag), Waiting> _waiting = [];
    private readonly Dictionary<(Guid UserId, string Tag), DateTimeOffset> _sent = [];
    private readonly SemaphoreSlim _signal = new(0);

    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IUserManager _userManager;
    private readonly IDeviceManager _deviceManager;
    private readonly IPushSender _sender;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PushOutbox> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PushOutbox"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="deviceManager">Which devices are signed in.</param>
    /// <param name="sender">What sends the messages.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public PushOutbox(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        IUserManager userManager,
        IDeviceManager deviceManager,
        IPushSender sender,
        TimeProvider timeProvider,
        ILogger<PushOutbox> logger)
    {
        _dbProvider = dbProvider;
        _userManager = userManager;
        _deviceManager = deviceManager;
        _sender = sender;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _signal.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Adds something to send. It takes the place of what waits about the same.
    /// </summary>
    /// <param name="userId">Whose devices.</param>
    /// <param name="notification">What to send.</param>
    /// <param name="isInBell">Whether an open app shows it too.</param>
    /// <param name="hasOpenApp">Whether the person has the app open somewhere.</param>
    /// <param name="isExpected">Whether it is sent in quiet hours too.</param>
    internal void Put(Guid userId, NotificationDto notification, bool isInBell, bool hasOpenApp, bool isExpected = false)
    {
        var now = _timeProvider.GetUtcNow();
        var key = (userId, notification.Tag);
        var due = now + (hasOpenApp ? OpenAppPause : TimeSpan.Zero);
        if (notification.Event == NotificationEvent.GroupInvited)
        {
            due = now + InvitationPause;
        }

        lock (_lock)
        {
            if (notification.Event == NotificationEvent.ChatMessage && _sent.TryGetValue(key, out var last) && last + ChatPause > due)
            {
                due = last + ChatPause;
            }

            _waiting[key] = new Waiting(notification, isInBell, due, isExpected);
        }

        _signal.Release();
    }

    /// <summary>
    /// Leaves out what an open app showed.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="ids">The ids of the notifications.</param>
    internal void MarkShown(Guid userId, IReadOnlyCollection<long> ids)
    {
        lock (_lock)
        {
            foreach (var key in _waiting.Where(i => i.Key.UserId.Equals(userId) && i.Value.Notification is { } shown && ids.Contains(shown.Id)).Select(i => i.Key).ToList())
            {
                _waiting.Remove(key);
            }
        }
    }

    /// <summary>
    /// Leaves out what was read before it was sent.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="tag">What it is about.</param>
    internal void Drop(Guid userId, string tag)
    {
        lock (_lock)
        {
            _waiting.Remove((userId, tag));
        }
    }

    /// <summary>
    /// Takes something back, also from devices that show it already.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="tag">What it is about.</param>
    internal void TakeBack(Guid userId, string tag)
    {
        lock (_lock)
        {
            _waiting.Remove((userId, tag));
            if (!_sent.Remove((userId, tag)))
            {
                return;
            }

            _waiting[(userId, tag)] = new Waiting(null, false, _timeProvider.GetUtcNow(), false);
        }

        _signal.Release();
    }

    /// <summary>
    /// Sends what is due. Internal for the tests.
    /// </summary>
    /// <returns>A task.</returns>
    internal async Task SendDueAsync()
    {
        List<(Guid UserId, string Tag, Waiting What)> due;
        lock (_lock)
        {
            var now = _timeProvider.GetUtcNow();
            due = _waiting.Where(i => i.Value.Due <= now).Select(i => (i.Key.UserId, i.Key.Tag, i.Value)).ToList();
            due.ForEach(i => _waiting.Remove((i.UserId, i.Tag)));
            foreach (var old in _sent.Where(i => i.Value + _rememberFor < now).Select(i => i.Key).ToList())
            {
                _sent.Remove(old);
            }
        }

        foreach (var (userId, tag, what) in due)
        {
            try
            {
                await SendAsync(userId, tag, what).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not send a message to the devices of {UserId}", userId);
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await _signal.WaitAsync(GetPause(), stoppingToken).ConfigureAwait(false);
            await SendDueAsync().ConfigureAwait(false);
        }
    }

    private static TimeSpan GetKeepFor(NotificationEvent? what)
        => what switch
        {
            // Nobody needs to hear in the morning that a group started last night
            NotificationEvent.GroupStarted or NotificationEvent.PlanSoon => TimeSpan.FromMinutes(30),
            NotificationEvent.GroupInvited or NotificationEvent.ChatMessage => TimeSpan.FromDays(1),
            _ => TimeSpan.FromDays(3)
        };

    private TimeSpan GetPause()
    {
        lock (_lock)
        {
            if (_waiting.Count == 0)
            {
                return Timeout.InfiniteTimeSpan;
            }

            var pause = _waiting.Values.Min(i => i.Due) - _timeProvider.GetUtcNow();
            return pause > TimeSpan.Zero ? pause : TimeSpan.Zero;
        }
    }

    private async Task SendAsync(Guid userId, string tag, Waiting what)
    {
        if (_userManager.GetUserById(userId) is not { } user || user.HasPermission(PermissionKind.IsDisabled))
        {
            return;
        }

        List<PushDevice> devices;
        NotificationSettingsDto settings;
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            devices = await context.PushDevices.AsNoTracking().Where(i => i.UserId.Equals(userId)).ToListAsync().ConfigureAwait(false);
            settings = await NotificationRules.ReadAsync(context, userId).ConfigureAwait(false);
        }

        var now = _timeProvider.GetUtcNow();
        var notification = what.Notification;
        var receivers = devices
            .Where(i => IsSignedIn(i) && (notification is null
                ? !PushAddress.IsApple(i.Endpoint)
                : what.IsExpected || !NotificationRules.IsQuiet(settings, notification.Kind, i.TimeZone, now)))
            .ToList();
        if (receivers.Count == 0)
        {
            return;
        }

        if (notification is not null)
        {
            // Only what is needed to find the words. Why something was declined can be read in the app.
            var details = notification.Details with { Reason = null, Text = settings.ShowsChatText ? notification.Details.Text : null };
            notification = notification with { Details = details };
            lock (_lock)
            {
                _sent[(userId, tag)] = now;
            }
        }

        foreach (var device in receivers)
        {
            _sender.Queue(new PushJob(device, new PushPayload(tag, notification, what.IsInBell), notification?.Kind == NotificationKind.Group || notification?.Event == NotificationEvent.PlanSoon, GetKeepFor(notification?.Event)));
        }
    }

    private bool IsSignedIn(PushDevice device)
        => _deviceManager.GetDevices(new DeviceQuery { UserId = device.UserId, DeviceId = device.DeviceId }).TotalRecordCount > 0;

    /// <summary>
    /// Something that waits.
    /// </summary>
    /// <param name="Notification">What to show, or null to take it back.</param>
    /// <param name="IsInBell">Whether an open app shows it too.</param>
    /// <param name="Due">When to send it.</param>
    /// <param name="IsExpected">Whether it is sent in quiet hours too.</param>
    private sealed record Waiting(NotificationDto? Notification, bool IsInBell, DateTimeOffset Due, bool IsExpected);
}
