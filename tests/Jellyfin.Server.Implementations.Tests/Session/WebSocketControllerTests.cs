using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Session;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Net.WebSocketMessages;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Session;

/// <summary>
/// One browser with several tabs, which are one session.
/// </summary>
public sealed class WebSocketControllerTests : IDisposable
{
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly List<string> _received = [];
    private readonly SessionInfo _session;
    private readonly WebSocketController _controller;
    private DateTime _now = new(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);

    public WebSocketControllerTests()
    {
        _session = new SessionInfo(_sessions.Object, NullLogger.Instance);
        _controller = new WebSocketController(NullLogger<WebSocketController>.Instance, _session, _sessions.Object);
        _session.AddController(_controller);
    }

    public void Dispose() => _controller.Dispose();

    [Theory]
    [InlineData(SessionMessageType.SyncPlayCommand)]
    [InlineData(SessionMessageType.SyncPlayGroupUpdate)]
    [InlineData(SessionMessageType.Playstate)]
    [InlineData(SessionMessageType.Play)]
    [InlineData(SessionMessageType.GeneralCommand)]
    public async Task SendMessage_ANewerTabIsOpen_GoesToTheTabThatWatches(SessionMessageType type)
    {
        Open("film");
        Open("home");
        _session.WatchingTab = "film";

        await SendAsync(type);

        Assert.Equal(["film"], _received);
    }

    [Theory]
    [InlineData(SessionMessageType.WatchTogether)]
    [InlineData(SessionMessageType.Social)]
    [InlineData(SessionMessageType.Notifications)]
    public async Task SendMessage_WhatEverybodyMayKnow_GoesToEveryTab(SessionMessageType type)
    {
        Open("film");
        Open("home");
        _session.WatchingTab = "film";

        await SendAsync(type);

        Assert.Equal(["film", "home"], _received);
    }

    [Fact]
    public async Task SendMessage_TheWatchingTabIsGone_DoesNotReachAnotherOne()
    {
        var film = Open("film");
        Open("home");
        _session.WatchingTab = "film";
        Close(film);

        await SendAsync(SessionMessageType.SyncPlayCommand);

        Assert.Empty(_received);
    }

    [Fact]
    public async Task SendMessage_AnAppWithoutTabs_GoesToItsNewestConnection()
    {
        Open(null);
        Open(null, "newest");

        await SendAsync(SessionMessageType.SyncPlayCommand);
        await SendAsync(SessionMessageType.UserDataChanged);

        Assert.Equal(["newest", "newest"], _received);
    }

    [Fact]
    public async Task SendMessage_TheWatchingTabCameBack_GoesToItsNewestConnection()
    {
        Open("film", "old");
        Open("film", "new");
        Open("home");
        _session.WatchingTab = "film";

        await SendAsync(SessionMessageType.SyncPlayCommand);

        Assert.Equal(["new"], _received);
    }

    [Fact]
    public void Closing_TheWatchingTab_IsReportedWhileOthersAreOpen()
    {
        var film = Open("film");
        Open("home");
        _session.WatchingTab = "film";

        Assert.True(_session.IsWatchedInAnotherTab("home"));
        Close(film);

        _sessions.Verify(m => m.OnWatchingTabClosed(_session), Times.Once);
        Assert.False(_session.IsWatchedInAnotherTab("home"));
    }

    [Fact]
    public void Closing_AnotherTab_OrAnOldConnectionOfTheSame_IsNotReported()
    {
        var old = Open("film");
        Open("film");
        var home = Open("home");
        _session.WatchingTab = "film";

        Close(home);
        Close(old);

        _sessions.Verify(m => m.OnWatchingTabClosed(It.IsAny<SessionInfo>()), Times.Never);
        Assert.False(_session.IsWatchedInAnotherTab("film"));
    }

    private static void Close(Mock<IWebSocketConnection> socket)
    {
        socket.Setup(m => m.State).Returns(WebSocketState.Closed);
        socket.Raise(m => m.Closed += null, socket.Object, EventArgs.Empty);
    }

    private Mock<IWebSocketConnection> Open(string? tab, string? name = null)
    {
        var socket = new Mock<IWebSocketConnection>();
        _now = _now.AddSeconds(1);
        socket.Setup(m => m.State).Returns(WebSocketState.Open);
        socket.Setup(m => m.LastActivityDate).Returns(_now);
        socket
            .Setup(m => m.SendAsync(It.IsAny<OutboundWebSocketMessage<string>>(), It.IsAny<CancellationToken>()))
            .Callback(() => _received.Add(name ?? tab ?? "none"))
            .Returns(Task.CompletedTask);
        _controller.AddWebSocket(socket.Object, tab);
        return socket;
    }

    private Task SendAsync(SessionMessageType type) => _controller.SendMessage(type, Guid.NewGuid(), "text", TestContext.Current.CancellationToken);
}
