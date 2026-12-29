using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.ConnectedApps;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Notifications;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Model.ConnectedApps;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ConnectedApps;

/// <summary>
/// Administrators hear once that an app does not work any more.
/// </summary>
public sealed class ConnectedAppsWatcherTests : IDisposable
{
    private readonly Clock _clock = new();
    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _ben = new("ben", "provider", "provider");
    private readonly Mock<IConnectedApps> _apps = new();
    private readonly Mock<INotifications> _notifications = new();
    private readonly List<NotificationDraft> _told = [];
    private readonly ConnectedAppsOptions _options = new();
    private readonly List<ConnectedAppsWatcher> _watchers = [];

    private ConnectedAppsWatchOptions _known = new();
    private int _withdrawn;
    private bool _isDown;
    private ConnectedAppsWatcher _watcher;

    public ConnectedAppsWatcherTests()
    {
        _anna.SetPermission(PermissionKind.IsAdministrator, true);
        _options.Radarr.Url = "http://nas:7878";
        _apps.Setup(m => m.Options).Returns(_options);
        _apps.Setup(m => m.IsSet(It.IsAny<ConnectedAppKind>())).Returns((ConnectedAppKind kind) => _options.Get(kind).Url.Length > 0);
        _apps.Setup(m => m.SendAsync<JsonNode>(It.IsAny<ConnectedAppKind>(), HttpMethod.Get, It.IsAny<string>(), null, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Returns(() => _isDown ? Task.FromException<JsonNode?>(new ConnectedAppException(ConnectedAppState.Unreachable, "No answer")) : Task.FromResult<JsonNode?>(null));
        _notifications.Setup(m => m.Add(It.IsAny<NotificationDraft>())).Callback(_told.Add);
        _notifications.Setup(m => m.Withdraw("app:Radarr", It.IsAny<IReadOnlyCollection<Guid>>(), true)).Callback(() => _withdrawn++);
        _watcher = Start();
    }

    public void Dispose() => _watchers.ForEach(i => i.Dispose());

    [Fact]
    public async Task StoppedApp_IsToldOnce_AndNotEveryHour()
    {
        await LookForAsync(10);
        _isDown = true;
        await LookForAsync(15);
        Assert.Empty(_told);
        await LookForAsync(600);
        var draft = Assert.Single(_told);
        Assert.Equal((NotificationKind.AdminApps, NotificationEvent.AppStopped, "app:Radarr", "Radarr"), (draft.Kind, draft.Event, draft.Topic, draft.Details.Title));
        Assert.Equal([_anna.Id], draft.UserIds);

        // It is remembered over a restart too
        _watcher = Start();
        await LookForAsync(60);
        Assert.Single(_told);
    }

    [Fact]
    public async Task ShortBreak_WorriesNobody()
    {
        await LookForAsync(10);
        for (var i = 0; i < 5; i++)
        {
            _isDown = true;
            await LookForAsync(10);
            _isDown = false;
            await LookForAsync(5);
        }

        Assert.Empty(_told);
    }

    [Fact]
    public async Task AppThatComesAndGoes_IsTheSameTrouble_UntilItWorkedForAWhile()
    {
        await LookForAsync(10);
        _isDown = true;
        await LookForAsync(30);
        _isDown = false;
        await LookForAsync(10);
        Assert.True(_withdrawn > 0);
        _isDown = true;
        await LookForAsync(60);
        Assert.Single(_told);

        _isDown = false;
        await LookForAsync(40);
        _isDown = true;
        await LookForAsync(30);
        Assert.Equal(2, _told.Count);
    }

    [Fact]
    public async Task AppThatNeverWorked_IsStillBeingSetUp()
    {
        _isDown = true;
        await LookForAsync(120);
        Assert.Empty(_told);
    }

    [Fact]
    public async Task OtherAddressOrDisconnected_IsForgotten()
    {
        await LookForAsync(10);
        _isDown = true;
        await LookForAsync(30);
        Assert.Single(_told);

        _options.Radarr.Url = "http://other:7878";
        await LookForAsync(60);
        Assert.Single(_told);
        Assert.True(_withdrawn > 0);
        Assert.Empty(_known.Told);

        _isDown = false;
        await LookForAsync(5);
        Assert.Equal([ConnectedAppKind.Radarr], _known.Worked);
        _options.Radarr.Url = string.Empty;
        await LookForAsync(5);
        Assert.Empty(_known.Worked);
    }

    private ConnectedAppsWatcher Start()
    {
        var users = new Mock<IUserManager>();
        users.Setup(m => m.GetUsers()).Returns([_anna, _ben]);
        var configuration = new Mock<IConfigurationManager>();
        configuration.Setup(m => m.GetConfiguration(ConnectedAppsWatchOptions.ConfigurationKey)).Returns(() => _known);
        configuration.Setup(m => m.SaveConfiguration(ConnectedAppsWatchOptions.ConfigurationKey, It.IsAny<object>())).Callback((string _, object options) => _known = (ConnectedAppsWatchOptions)options);
        var watcher = new ConnectedAppsWatcher(_apps.Object, _notifications.Object, users.Object, configuration.Object, _clock, NullLogger<ConnectedAppsWatcher>.Instance);
        _watchers.Add(watcher);
        return watcher;
    }

    private async Task LookForAsync(int minutes)
    {
        for (var i = 0; i < minutes; i += 5)
        {
            await _watcher.LookAsync(CancellationToken.None);
            _clock.Advance(ConnectedAppsWatcher.LookEvery);
        }
    }
}
