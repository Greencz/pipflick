#pragma warning disable CS1591

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Net.WebSocketMessages;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Session
{
    public sealed class WebSocketController : ISessionController, IAsyncDisposable, IDisposable
    {
        private readonly ILogger<WebSocketController> _logger;
        private readonly ISessionManager _sessionManager;
        private readonly SessionInfo _session;

        private readonly List<(IWebSocketConnection Socket, string? Tab)> _sockets;
        private readonly ReaderWriterLockSlim _socketsLock;
        private bool _disposed = false;

        public WebSocketController(
            ILogger<WebSocketController> logger,
            SessionInfo session,
            ISessionManager sessionManager)
        {
            _logger = logger;
            _session = session;
            _sessionManager = sessionManager;
            _sockets = new();
            _socketsLock = new();
        }

        private bool HasOpenSockets
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                try
                {
                    _socketsLock.EnterReadLock();
                    return _sockets.Any(i => i.Socket.State == WebSocketState.Open);
                }
                finally
                {
                    _socketsLock.ExitReadLock();
                }
            }
        }

        /// <inheritdoc />
        public bool SupportsMediaControl => HasOpenSockets;

        /// <inheritdoc />
        public bool IsSessionActive => HasOpenSockets;

        /// <inheritdoc />
        public bool HasTab(string tab)
        {
            if (_disposed)
            {
                return false;
            }

            try
            {
                _socketsLock.EnterReadLock();
                return _sockets.Any(i => i.Socket.State == WebSocketState.Open && string.Equals(i.Tab, tab, StringComparison.Ordinal));
            }
            finally
            {
                _socketsLock.ExitReadLock();
            }
        }

        public void AddWebSocket(IWebSocketConnection connection, string? tab = null)
        {
            _logger.LogDebug("Adding websocket to session {Session}", _session.Id);
            ObjectDisposedException.ThrowIf(_disposed, this);
            try
            {
                _socketsLock.EnterWriteLock();
                _sockets.Add((connection, tab));
                connection.Closed += OnConnectionClosed;
            }
            finally
            {
                _socketsLock.ExitWriteLock();
            }
        }

        private async void OnConnectionClosed(object? sender, EventArgs e)
        {
            var connection = sender as IWebSocketConnection ?? throw new ArgumentException($"{nameof(sender)} is not of type {nameof(IWebSocketConnection)}", nameof(sender));
            _logger.LogDebug("Removing websocket from session {Session}", _session.Id);
            ObjectDisposedException.ThrowIf(_disposed, this);
            string? tab;
            try
            {
                _socketsLock.EnterWriteLock();
                tab = _sockets.Find(i => ReferenceEquals(i.Socket, connection)).Tab;
                _sockets.RemoveAll(i => ReferenceEquals(i.Socket, connection));
                connection.Closed -= OnConnectionClosed;
            }
            finally
            {
                _socketsLock.ExitWriteLock();
            }

            // The other tabs keep the session, but the group must not wait for a tab that is gone
            if (tab is not null && string.Equals(tab, _session.WatchingTab, StringComparison.Ordinal) && !HasTab(tab))
            {
                _sessionManager.OnWatchingTabClosed(_session);
            }

            await _sessionManager.CloseIfNeededAsync(_session).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public Task SendMessage<T>(
            SessionMessageType name,
            Guid messageId,
            T data,
            CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            List<IWebSocketConnection> receivers;
            try
            {
                _socketsLock.EnterReadLock();
                receivers = GetReceivers(name);
            }
            finally
            {
                _socketsLock.ExitReadLock();
            }

            return Task.WhenAll(receivers.Select(socket => socket.SendAsync(
                new OutboundWebSocketMessage<T>
                {
                    Data = data,
                    MessageType = name,
                    MessageId = messageId
                },
                cancellationToken)));
        }

        /// <summary>
        /// Chooses who gets a message when the browser has more than one tab open.
        /// </summary>
        private List<IWebSocketConnection> GetReceivers(SessionMessageType name)
        {
            var open = _sockets.Where(i => i.Socket.State == WebSocketState.Open).ToList();

            // What everybody may know, no matter which tab they look at
            if (name is SessionMessageType.WatchTogether or SessionMessageType.Social or SessionMessageType.Notifications)
            {
                return open.ConvertAll(i => i.Socket);
            }

            var isForGroup = name is SessionMessageType.SyncPlayCommand or SessionMessageType.SyncPlayGroupUpdate;
            var isForPlayer = name is SessionMessageType.Play or SessionMessageType.Playstate or SessionMessageType.GeneralCommand;
            if ((isForGroup || isForPlayer) && _session.WatchingTab is { } watching)
            {
                var ofWatching = open.Where(i => string.Equals(i.Tab, watching, StringComparison.Ordinal)).ToList();

                // Another tab could only do harm with the messages of the group
                if (isForGroup || ofWatching.Count > 0)
                {
                    open = ofWatching;
                }
            }

            return open.Count == 0 ? [] : [open.MaxBy(i => i.Socket.LastActivityDate).Socket];
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _socketsLock.EnterWriteLock();
                foreach (var (socket, _) in _sockets)
                {
                    socket.Closed -= OnConnectionClosed;
                    socket.Dispose();
                }

                _sockets.Clear();
            }
            finally
            {
                _socketsLock.ExitWriteLock();
            }

            _socketsLock.Dispose();
            _disposed = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _socketsLock.EnterWriteLock();
                foreach (var (socket, _) in _sockets)
                {
                    socket.Closed -= OnConnectionClosed;
                    await socket.DisposeAsync().ConfigureAwait(false);
                }

                _sockets.Clear();
            }
            finally
            {
                _socketsLock.ExitWriteLock();
            }

            _socketsLock.Dispose();
            _disposed = true;
        }
    }
}
