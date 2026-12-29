using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Model.ConnectedApps;
using MediaBrowser.Model.Notifications;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Tells administrators once when an app that worked does not answer any more for a while.
/// </summary>
public sealed class ConnectedAppsWatcher : BackgroundService
{
    /// <summary>
    /// How often it looks.
    /// </summary>
    internal static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(5);

    /// <summary>
    /// An update or a restart of the computer is no reason to worry anybody.
    /// </summary>
    internal static readonly TimeSpan WorriesAfter = TimeSpan.FromMinutes(15);

    /// <summary>
    /// One that comes and goes is the same trouble all the time, so it has to work this long before it counts as mended.
    /// </summary>
    internal static readonly TimeSpan MendedAfter = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(20);

    private readonly Dictionary<ConnectedAppKind, Watched> _watched = [];
    private readonly IConnectedApps _apps;
    private readonly INotifications _notifications;
    private readonly IUserManager _userManager;
    private readonly IConfigurationManager _configurationManager;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ConnectedAppsWatcher> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectedAppsWatcher"/> class.
    /// </summary>
    /// <param name="apps">The connected apps.</param>
    /// <param name="notifications">What people should hear about.</param>
    /// <param name="userManager">The users.</param>
    /// <param name="configurationManager">Where it is remembered who was told what.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public ConnectedAppsWatcher(
        IConnectedApps apps,
        INotifications notifications,
        IUserManager userManager,
        IConfigurationManager configurationManager,
        TimeProvider timeProvider,
        ILogger<ConnectedAppsWatcher> logger)
    {
        _apps = apps;
        _notifications = notifications;
        _userManager = userManager;
        _configurationManager = configurationManager;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Looks at all of them once. Internal for the tests.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    internal async Task LookAsync(CancellationToken cancellationToken)
    {
        foreach (var kind in Enum.GetValues<ConnectedAppKind>())
        {
            var url = _apps.IsSet(kind) ? _apps.Options.Get(kind).Url : null;
            var isNew = !_watched.TryGetValue(kind, out var watched);
            if (watched is null || !string.Equals(watched.Url, url, StringComparison.Ordinal))
            {
                // What was known about another address says nothing about this one
                if (!isNew || url is null)
                {
                    Forget(kind);
                }

                _watched[kind] = watched = new Watched(url);
            }

            if (url is not null)
            {
                await LookAsync(kind, watched, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(LookEvery, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await LookAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Could not look after the connected apps");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The server stops
        }
    }

    private async Task LookAsync(ConnectedAppKind kind, Watched watched, CancellationToken cancellationToken)
    {
        var state = ConnectedAppState.Connected;
        try
        {
            await _apps.SendAsync<JsonNode>(kind, HttpMethod.Get, ConnectedAppProbe.GetStatusPath(kind), null, _timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (ConnectedAppException ex)
        {
            state = ex.State;
        }

        var now = _timeProvider.GetUtcNow();
        var known = GetKnown();
        if (state == ConnectedAppState.Connected)
        {
            watched.DownSince = null;
            watched.UpSince ??= now;
            if (!known.Worked.Contains(kind))
            {
                Remember([.. known.Worked, kind], known.Told);
            }
            else if (known.Told.Contains(kind))
            {
                _notifications.Withdraw(NotificationTopics.App(kind), isGone: true);
                if (now - watched.UpSince >= MendedAfter)
                {
                    Remember(known.Worked, known.Told.Where(i => i != kind));
                }
            }

            return;
        }

        watched.UpSince = null;
        watched.DownSince ??= now;
        if (now - watched.DownSince < WorriesAfter || !known.Worked.Contains(kind) || known.Told.Contains(kind))
        {
            return;
        }

        _logger.LogWarning("{App} has not worked for {Minutes} minutes: {State}", kind, (int)(now - watched.DownSince.Value).TotalMinutes, state);
        Remember(known.Worked, [.. known.Told, kind]);
        _notifications.Add(new NotificationDraft
        {
            Kind = NotificationKind.AdminApps,
            Event = NotificationEvent.AppStopped,
            UserIds = _userManager.GetUsers().Where(i => i.HasPermission(PermissionKind.IsAdministrator)).Select(i => i.Id).ToList(),
            Topic = NotificationTopics.App(kind),
            Details = new NotificationDetails { Title = kind.ToString() }
        });
    }

    private void Forget(ConnectedAppKind kind)
    {
        var known = GetKnown();
        if (known.Told.Contains(kind))
        {
            _notifications.Withdraw(NotificationTopics.App(kind), isGone: true);
        }

        if (known.Told.Contains(kind) || known.Worked.Contains(kind))
        {
            Remember(known.Worked.Where(i => i != kind), known.Told.Where(i => i != kind));
        }
    }

    private ConnectedAppsWatchOptions GetKnown() => (ConnectedAppsWatchOptions)_configurationManager.GetConfiguration(ConnectedAppsWatchOptions.ConfigurationKey);

    private void Remember(IEnumerable<ConnectedAppKind> worked, IEnumerable<ConnectedAppKind> told)
        => _configurationManager.SaveConfiguration(ConnectedAppsWatchOptions.ConfigurationKey, new ConnectedAppsWatchOptions { Worked = worked.ToArray(), Told = told.ToArray() });

    private sealed class Watched(string? url)
    {
        public string? Url { get; } = url;

        public DateTimeOffset? DownSince { get; set; }

        public DateTimeOffset? UpSince { get; set; }
    }
}
