#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Extensions;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Controller.SyncPlay.GroupStates;
using MediaBrowser.Controller.SyncPlay.PlaybackRequests;
using MediaBrowser.Controller.SyncPlay.Queue;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.SyncPlay
{
    /// <summary>
    /// Class Group.
    /// </summary>
    /// <remarks>
    /// Class is not thread-safe, external locking is required when accessing methods.
    /// </remarks>
    public class Group : IGroupStateContext
    {
        /// <summary>
        /// The default value of <see cref="GroupWaitTimeout"/>, in milliseconds.
        /// </summary>
        internal const long DefaultGroupWaitTimeout = 30000;

        /// <summary>
        /// The default value of <see cref="AdWaitTimeout"/>, in milliseconds. Two long advertisements in a row fit in.
        /// </summary>
        internal const long DefaultAdWaitTimeout = 180000;

        /// <summary>
        /// The logger.
        /// </summary>
        private readonly ILogger<Group> _logger;

        /// <summary>
        /// The logger factory.
        /// </summary>
        private readonly ILoggerFactory _loggerFactory;

        /// <summary>
        /// The user manager.
        /// </summary>
        private readonly IUserManager _userManager;

        /// <summary>
        /// The session manager.
        /// </summary>
        private readonly ISessionManager _sessionManager;

        /// <summary>
        /// The library manager.
        /// </summary>
        private readonly ILibraryManager _libraryManager;

        /// <summary>
        /// The participants, or members of the group.
        /// </summary>
        private readonly Dictionary<string, GroupMember> _participants = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The sessions of the participants, which only carry identifiers.
        /// </summary>
        private readonly Dictionary<string, SessionInfo> _participantSessions = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The internal group state.
        /// </summary>
        private IGroupState _state;

        /// <summary>
        /// The addresses from the internet this group can play, by the id that stands in the queue.
        /// </summary>
        private Dictionary<Guid, WatchGroupSetupLink> _links = [];

        /// <summary>
        /// When the group started to wait, on the clock of <see cref="Environment.TickCount64"/>.
        /// </summary>
        private long? _waitingSince;

        /// <summary>
        /// The user whose request is being handled.
        /// </summary>
        private Guid? _actingUserId;

        /// <summary>
        /// Initializes a new instance of the <see cref="Group" /> class.
        /// </summary>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="userManager">The user manager.</param>
        /// <param name="sessionManager">The session manager.</param>
        /// <param name="libraryManager">The library manager.</param>
        public Group(
            ILoggerFactory loggerFactory,
            IUserManager userManager,
            ISessionManager sessionManager,
            ILibraryManager libraryManager)
        {
            _loggerFactory = loggerFactory;
            _userManager = userManager;
            _sessionManager = sessionManager;
            _libraryManager = libraryManager;
            _logger = loggerFactory.CreateLogger<Group>();

            _state = new IdleGroupState(loggerFactory);
        }

        /// <summary>
        /// Gets the default ping value used for sessions.
        /// </summary>
        /// <value>The default ping.</value>
        public long DefaultPing { get; } = 500;

        /// <summary>
        /// Gets the maximum ping, in milliseconds, accepted from a session.
        /// </summary>
        /// <remarks>
        /// Pings are reported by clients and are scaled into the delays used to schedule playback,
        /// so an unbounded value lets a single session push the whole group's resume point
        /// arbitrarily far out, or overflow the arithmetic entirely. Anything above this is not a
        /// usable measurement for synchronisation.
        /// </remarks>
        /// <value>The maximum ping.</value>
        public long MaxPing { get; } = 10000;

        /// <summary>
        /// Gets the maximum time offset error accepted for dates reported by clients, in milliseconds.
        /// </summary>
        /// <value>The maximum time offset error.</value>
        public long TimeSyncOffset { get; } = 2000;

        /// <summary>
        /// Gets the maximum offset error accepted for position reported by clients, in milliseconds.
        /// </summary>
        /// <value>The maximum offset error.</value>
        public long MaxPlaybackOffset { get; } = 500;

        /// <summary>
        /// Gets the maximum time, in milliseconds, the group waits for its members to report ready.
        /// </summary>
        /// <value>The group-wait timeout.</value>
        internal long GroupWaitTimeout { get; init; } = DefaultGroupWaitTimeout;

        /// <summary>
        /// Gets the time to wait for somebody who has to watch an advertisement, in milliseconds.
        /// </summary>
        /// <value>The time after which the group goes on by itself.</value>
        internal long AdWaitTimeout { get; init; } = DefaultAdWaitTimeout;

        /// <summary>
        /// Gets the <see cref="Environment.TickCount64"/> value at which the group gives up waiting
        /// for its members, or <c>null</c> when it is not waiting for anyone.
        /// </summary>
        /// <value>The group-wait deadline.</value>
        internal long? GroupWaitDeadline { get; private set; }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The group identifier.</value>
        public Guid GroupId { get; init; } = Guid.NewGuid();

        /// <summary>
        /// Gets the ids of the users who may see and join the group, or null when everybody may.
        /// </summary>
        public IReadOnlySet<Guid> Members { get; private set; }

        /// <inheritdoc />
        public bool WaitsForEveryone { get; private set; } = true;

        /// <summary>
        /// Gets or sets the last snapshot that was passed on.
        /// </summary>
        internal WatchGroupSnapshot LastSnapshot { get; set; }

        /// <summary>
        /// Gets the group name.
        /// </summary>
        /// <value>The group name.</value>
        public string GroupName { get; private set; }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The group identifier.</value>
        public PlayQueueManager PlayQueue { get; } = new PlayQueueManager();

        /// <summary>
        /// Gets the runtime ticks of current playing item.
        /// </summary>
        /// <value>The runtime ticks of current playing item.</value>
        public long RunTimeTicks { get; private set; }

        /// <summary>
        /// Gets or sets the position ticks.
        /// </summary>
        /// <value>The position ticks.</value>
        public long PositionTicks { get; set; }

        /// <summary>
        /// Gets or sets the last activity.
        /// </summary>
        /// <value>The last activity.</value>
        public DateTime LastActivity { get; set; }

        /// <summary>
        /// Adds the session to the group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="canPlayLinks">Whether the app can play addresses from the internet.</param>
        private void AddSession(SessionInfo session, bool canPlayLinks = false)
        {
            _participants.TryAdd(
                session.Id,
                new GroupMember(session)
                {
                    Ping = DefaultPing,
                    IsBuffering = false
                });
            _participants[session.Id].CanPlayLinks |= canPlayLinks;

            _participantSessions[session.Id] = session;
        }

        /// <summary>
        /// Removes the session from the group.
        /// </summary>
        /// <param name="session">The session.</param>
        private void RemoveSession(SessionInfo session)
        {
            _participants.Remove(session.Id);
            _participantSessions.Remove(session.Id);
            UpdateGroupWaitDeadline(false);
        }

        /// <summary>
        /// Filters sessions of this group.
        /// </summary>
        /// <param name="fromId">The current session identifier.</param>
        /// <param name="type">The filtering type.</param>
        /// <returns>The list of sessions matching the filter.</returns>
        private IEnumerable<string> FilterSessions(string fromId, SyncPlayBroadcastType type)
        {
            return type switch
            {
                SyncPlayBroadcastType.CurrentSession => new string[] { fromId },
                SyncPlayBroadcastType.AllGroup => _participants
                    .Values
                    .Select(member => member.SessionId),
                SyncPlayBroadcastType.AllExceptCurrentSession => _participants
                    .Values
                    .Select(member => member.SessionId)
                    .Where(sessionId => !sessionId.Equals(fromId, StringComparison.OrdinalIgnoreCase)),
                SyncPlayBroadcastType.AllReady => _participants
                    .Values
                    .Where(member => !member.IsBuffering)
                    .Select(member => member.SessionId),
                _ => Enumerable.Empty<string>()
            };
        }

        /// <summary>
        /// Checks if a given user can access all items of a given queue, that is,
        /// the user has the required minimum parental access and has access to all required folders.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="queue">The queue.</param>
        /// <returns><c>true</c> if the user can access all the items in the queue, <c>false</c> otherwise.</returns>
        private bool HasAccessToQueue(User user, IReadOnlyList<Guid> queue)
        {
            // Check if queue is empty.
            if (queue is null || queue.Count == 0)
            {
                return true;
            }

            foreach (var itemId in queue)
            {
                // Only the members of a group have its addresses
                if (_links.ContainsKey(itemId))
                {
                    continue;
                }

                var item = _libraryManager.GetItemById(itemId);

                if (item is null || !item.IsVisibleStandalone(user))
                {
                    return false;
                }
            }

            return true;
        }

        private bool AllUsersHaveAccessToQueue(IReadOnlyList<Guid> queue)
        {
            // Check if queue is empty.
            if (queue is null || queue.Count == 0)
            {
                return true;
            }

            // Get list of users.
            var users = _participants
                .Values
                .Select(participant => _userManager.GetUserById(participant.UserId));

            // Find problematic users.
            var usersWithNoAccess = users.Where(user => !HasAccessToQueue(user, queue));

            // All users must be able to access the queue.
            return !usersWithNoAccess.Any();
        }

        /// <summary>
        /// Checks if the group is empty.
        /// </summary>
        /// <returns><c>true</c> if the group is empty, <c>false</c> otherwise.</returns>
        public bool IsGroupEmpty() => _participants.Count == 0;

        /// <summary>
        /// Checks whether a user may see and join the group.
        /// </summary>
        /// <param name="userId">The id of the user.</param>
        /// <returns><c>true</c> if the user may; <c>false</c> otherwise.</returns>
        public bool IsOpenTo(Guid userId) => Members is null || Members.Contains(userId);

        /// <summary>
        /// Applies the settings of a lasting group.
        /// </summary>
        /// <param name="setup">The settings.</param>
        public void Configure(WatchGroupSetup setup)
        {
            GroupName = setup.Name;
            Members = setup.Members;
            WaitsForEveryone = setup.WaitsForEveryone;
            _links = setup.Links.ToDictionary(link => link.Id);
            if (IsPlayingLink())
            {
                UpdateRunTime();
            }
        }

        /// <summary>
        /// Checks if the current item is an address from the internet.
        /// </summary>
        private bool IsPlayingLink() => _links.ContainsKey(PlayQueue.GetPlayingItemId());

        /// <summary>
        /// Looks up how long the current item is. The length of an address is 0 until a browser reports it.
        /// </summary>
        private void UpdateRunTime()
        {
            var itemId = PlayQueue.GetPlayingItemId();
            if (_links.TryGetValue(itemId, out var link))
            {
                RunTimeTicks = link.RunTimeTicks ?? 0;
                return;
            }

            RunTimeTicks = itemId.IsEmpty() ? 0 : _libraryManager.GetItemById(itemId)?.RunTimeTicks ?? 0;
        }

        /// <summary>
        /// Writes down who added the new items of the queue.
        /// </summary>
        private void SignQueue()
        {
            foreach (var item in PlayQueue.GetPlaylist())
            {
                item.IsLink = _links.TryGetValue(item.ItemId, out var link);
                item.AddedBy ??= link?.AddedBy ?? _actingUserId;
            }
        }

        /// <summary>
        /// Checks if the app of a member can play what the group watches now.
        /// </summary>
        private bool CanFollow(GroupMember member) => member.CanPlayLinks || !IsPlayingLink();

        /// <summary>
        /// Checks if the group has to wait for a member.
        /// </summary>
        private bool IsWaitingFor(GroupMember member)
            => member.IsBuffering
                && !member.IgnoreGroupWait
                && CanFollow(member)
                && (WaitsForEveryone || member.IsInAd || member.IsStarting);

        /// <summary>
        /// Puts a lasting group back where it was.
        /// </summary>
        /// <param name="setup">The group.</param>
        public void Restore(WatchGroupSetup setup)
        {
            Configure(setup);
            if (setup.Queue.Count == 0
                || setup.Queue.Any(id => !_links.ContainsKey(id) && _libraryManager.GetItemById(id) is null)
                || !SetPlayQueue(setup.Queue, setup.PlayingIndex, setup.PositionTicks))
            {
                return;
            }

            if (setup.QueueAddedBy.Count == setup.Queue.Count)
            {
                var playlist = PlayQueue.GetPlaylist();
                for (var i = 0; i < playlist.Count; i++)
                {
                    playlist[i].AddedBy = setup.QueueAddedBy[i].IsEmpty() ? null : setup.QueueAddedBy[i];
                }
            }

            SetState(new WaitingGroupState(_loggerFactory) { ResumePlaying = setup.IsPlaying });
        }

        /// <summary>
        /// Puts the new file of a film in the place of the old one. Those who watch it go on where they are.
        /// </summary>
        /// <param name="oldId">The item that is gone.</param>
        /// <param name="newId">The item that is here instead.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>Whether the group had it.</returns>
        public bool ReplaceItem(Guid oldId, Guid newId, CancellationToken cancellationToken)
        {
            var isPlayingIt = _state.Type != GroupStateType.Idle && PlayQueue.GetPlayingItemId().Equals(oldId);
            var now = GetSnapshot(false);
            if (!AllUsersHaveAccessToQueue([newId]) || !PlayQueue.ReplaceItem(oldId, newId))
            {
                return false;
            }

            if (isPlayingIt)
            {
                UpdateRunTime();
                PositionTicks = now.PositionTicks;
                LastActivity = DateTime.UtcNow;
                SetState(new WaitingGroupState(_loggerFactory) { ResumePlaying = now.IsPlaying });
                SetAllBuffering(true);
            }

            var session = _participantSessions.Values.FirstOrDefault();
            if (session is not null)
            {
                var update = GetPlayQueueUpdate(isPlayingIt ? PlayQueueUpdateReason.NewPlaylist : PlayQueueUpdateReason.Queue);
                SendGroupUpdate(session, SyncPlayBroadcastType.AllGroup, new SyncPlayPlayQueueUpdate(GroupId, update), cancellationToken);
            }

            return true;
        }

        /// <summary>
        /// Gets the sessions of users who may no longer be in the group.
        /// </summary>
        /// <returns>The sessions.</returns>
        public IReadOnlyList<SessionInfo> GetUnwantedSessions()
            => _participantSessions.Values.Where(session => !IsOpenTo(session.UserId)).ToList();

        /// <summary>
        /// Describes what the group is doing.
        /// </summary>
        /// <param name="isRoutine">Whether only the position moved on.</param>
        /// <returns>The snapshot.</returns>
        public WatchGroupSnapshot GetSnapshot(bool isRoutine)
        {
            var position = PositionTicks;
            if (_state.Type == GroupStateType.Playing)
            {
                position += Math.Max((DateTime.UtcNow - LastActivity).Ticks, 0);
            }

            return new WatchGroupSnapshot(
                GroupId,
                _participants.Values.Select(member => member.UserId).ToHashSet(),
                PlayQueue.GetPlaylist().Select(item => item.ItemId).ToList(),
                PlayQueue.PlayingItemIndex,
                SanitizePositionTicks(position),
                _state is PlayingGroupState || _state is WaitingGroupState { ResumePlaying: true },
                _state.Type == GroupStateType.Idle,
                isRoutine)
            {
                QueueAddedBy = PlayQueue.GetPlaylist().Select(item => item.AddedBy ?? Guid.Empty).ToList(),
                LeftOutSessions = _participants.Values.Where(member => !CanFollow(member)).Select(member => member.SessionId).ToList(),
                WaitsFor = _state.Type == GroupStateType.Waiting ? _participants.Values.Where(IsWaitingFor).Select(member => member.UserId).ToHashSet() : []
            };
        }

        /// <summary>
        /// Initializes the group with the session's info.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void CreateGroup(SessionInfo session, NewGroupRequest request, CancellationToken cancellationToken)
        {
            GroupName = request.GroupName;
            AddSession(session);

            var sessionIsPlayingAnItem = session.FullNowPlayingItem is not null;

            RestartCurrentItem();

            if (sessionIsPlayingAnItem)
            {
                var playlist = session.NowPlayingQueue.Select(item => item.Id).ToList();
                PlayQueue.Reset();
                PlayQueue.SetPlaylist(playlist);
                PlayQueue.SetPlayingItemById(session.FullNowPlayingItem.Id);
                RunTimeTicks = session.FullNowPlayingItem.RunTimeTicks ?? 0;
                PositionTicks = session.PlayState.PositionTicks ?? 0;

                // Maintain playstate.
                var waitingState = new WaitingGroupState(_loggerFactory)
                {
                    ResumePlaying = !session.PlayState.IsPaused
                };
                SetState(waitingState);
            }

            var updateSession = new SyncPlayGroupJoinedUpdate(GroupId, GetInfo());
            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, updateSession, cancellationToken);

            _state.SessionJoined(this, _state.Type, session, cancellationToken);

            _logger.LogInformation("Session {SessionId} created group {GroupId}.", session.Id, GroupId.ToString());
        }

        /// <summary>
        /// Adds the session to the group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void SessionJoin(SessionInfo session, JoinGroupRequest request, CancellationToken cancellationToken)
        {
            AddSession(session, request.CanPlayLinks);

            var updateSession = new SyncPlayGroupJoinedUpdate(GroupId, GetInfo());
            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, updateSession, cancellationToken);

            var updateOthers = new SyncPlayUserJoinedUpdate(GroupId, session.UserName);
            SendGroupUpdate(session, SyncPlayBroadcastType.AllExceptCurrentSession, updateOthers, cancellationToken);

            _state.SessionJoined(this, _state.Type, session, cancellationToken);

            _logger.LogInformation("Session {SessionId} joined group {GroupId}.", session.Id, GroupId.ToString());
        }

        /// <summary>
        /// Removes the session from the group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void SessionLeave(SessionInfo session, LeaveGroupRequest request, CancellationToken cancellationToken)
        {
            _state.SessionLeaving(this, _state.Type, session, cancellationToken);

            RemoveSession(session);

            var updateSession = new SyncPlayGroupLeftUpdate(GroupId, GroupId.ToString());
            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, updateSession, cancellationToken);

            var updateOthers = new SyncPlayUserLeftUpdate(GroupId, session.UserName);
            SendGroupUpdate(session, SyncPlayBroadcastType.AllExceptCurrentSession, updateOthers, cancellationToken);

            _logger.LogInformation("Session {SessionId} left group {GroupId}.", session.Id, GroupId.ToString());
        }

        /// <summary>
        /// Handles the requested action by the session.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The requested action.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void HandleRequest(SessionInfo session, IGroupPlaybackRequest request, CancellationToken cancellationToken)
        {
            // The server's job is to maintain a consistent state for clients to reference
            // and notify clients of state changes. The actual syncing of media playback
            // happens client side. Clients are aware of the server's time and use it to sync.
            _logger.LogInformation("Session {SessionId} requested {RequestType} in group {GroupId} that is {StateType}.", session.Id, request.Action, GroupId.ToString(), _state.Type);

            // Apply requested changes to this group given its current state.
            // Every request has a slightly different outcome depending on the group's state.
            // There are currently four different group states that accomplish different goals:
            // - Idle: in this state no media is playing and clients should be idle (playback is stopped).
            // - Waiting: in this state the group is waiting for all the clients to be ready to start the playback,
            //      that is, they've either finished loading the media for the first time or they've finished buffering.
            //      Once all clients report to be ready the group's state can change to Playing or Paused.
            // - Playing: clients have some media loaded and playback is unpaused.
            // - Paused: clients have some media loaded but playback is currently paused.
            _actingUserId = session.UserId;
            NoticeAd(session, request);
            request.Apply(this, _state, session, cancellationToken);
        }

        /// <summary>
        /// Gets the info about the group for the clients.
        /// </summary>
        /// <returns>The group info for the clients.</returns>
        public GroupInfoDto GetInfo()
        {
            var participants = _participants.Values.Select(session => session.UserName).Distinct().ToList();
            return new GroupInfoDto(GroupId, GroupName, _state.Type, participants, DateTime.UtcNow);
        }

        /// <summary>
        /// Checks if a user has access to all content in the play queue.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <returns><c>true</c> if the user can access the play queue; <c>false</c> otherwise.</returns>
        public bool HasAccessToPlayQueue(User user)
        {
            var items = PlayQueue.GetPlaylist().Select(item => item.ItemId).ToList();
            return HasAccessToQueue(user, items);
        }

        /// <inheritdoc />
        public void SetIgnoreGroupWait(SessionInfo session, bool ignoreGroupWait)
        {
            if (_participants.TryGetValue(session.Id, out GroupMember value))
            {
                value.IgnoreGroupWait = ignoreGroupWait;
            }

            UpdateGroupWaitDeadline(false);
        }

        /// <inheritdoc />
        public bool WaitsForAd(SessionInfo session)
            => _participants.TryGetValue(session.Id, out var member) && member.IsInAd && !member.IsLeftBehind && CanFollow(member);

        /// <inheritdoc />
        public bool CanFollow(SessionInfo session)
            => !_participants.TryGetValue(session.Id, out var member) || CanFollow(member);

        /// <summary>
        /// Remembers whose advertisement is running.
        /// </summary>
        private void NoticeAd(SessionInfo session, IGroupPlaybackRequest request)
        {
            if (!_participants.TryGetValue(session.Id, out var member))
            {
                return;
            }

            if (request is BufferGroupRequest bufferRequest)
            {
                member.IsInAd = bufferRequest.IsAd;
                UpdateGroupWaitDeadline(false);
            }
            else if (request is ReadyGroupRequest)
            {
                var wasInAd = member.IsInAd;
                member.IsInAd = false;
                member.IsLeftBehind = false;
                // The others get the usual time again, not what the advertisement left over
                UpdateGroupWaitDeadline(wasInAd);
            }
        }

        /// <inheritdoc />
        public void SetState(IGroupState state)
        {
            _logger.LogInformation("Group {GroupId} switching from {FromStateType} to {ToStateType}.", GroupId.ToString(), _state.Type, state.Type);
            _state = state;

            if (state.Type != GroupStateType.Waiting)
            {
                GroupWaitDeadline = null;
                _waitingSince = null;
            }
        }

        /// <inheritdoc />
        public Task SendGroupUpdate<T>(SessionInfo from, SyncPlayBroadcastType type, GroupUpdate<T> message, CancellationToken cancellationToken)
        {
            IEnumerable<Task> GetTasks()
            {
                foreach (var sessionId in FilterSessions(from.Id, type))
                {
                    if (message is SyncPlayPlayQueueUpdate queueUpdate
                        && _participants.TryGetValue(sessionId, out var member)
                        && !member.CanPlayLinks
                        && (_links.Count > 0 || member.IsLeftOut))
                    {
                        yield return SendQueueWithoutLinks(member, queueUpdate, cancellationToken);
                        continue;
                    }

                    yield return _sessionManager.SendSyncPlayGroupUpdate(sessionId, message, cancellationToken);
                }
            }

            return Task.WhenAll(GetTasks());
        }

        /// <summary>
        /// Other apps look every item up in the library and get lost at an address, so they only hear about the library.
        /// </summary>
        private async Task SendQueueWithoutLinks(GroupMember member, SyncPlayPlayQueueUpdate message, CancellationToken cancellationToken)
        {
            var update = message.Data;
            var wasLeftOut = member.IsLeftOut;
            member.IsLeftOut = !CanFollow(member);

            var playlist = member.IsLeftOut ? [] : update.Playlist.Where(item => !_links.ContainsKey(item.ItemId)).ToList();
            var playingId = PlayQueue.GetPlayingItemPlaylistId();
            var reason = wasLeftOut || member.IsLeftOut ? PlayQueueUpdateReason.NewPlaylist : update.Reason;
            var stop = member.IsLeftOut && !wasLeftOut ? NewSyncPlayCommand(SendCommandType.Stop) : null;

            await _sessionManager.SendSyncPlayGroupUpdate(
                member.SessionId,
                new SyncPlayPlayQueueUpdate(
                    GroupId,
                    new PlayQueueUpdate(
                        reason,
                        update.LastUpdate,
                        playlist,
                        playlist.FindIndex(item => item.PlaylistItemId.Equals(playingId)),
                        update.StartPositionTicks,
                        update.IsPlaying,
                        update.ShuffleMode,
                        update.RepeatMode)),
                cancellationToken).ConfigureAwait(false);

            if (stop is not null)
            {
                await _sessionManager.SendSyncPlayCommand(member.SessionId, stop, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        public Task SendCommand(SessionInfo from, SyncPlayBroadcastType type, SendCommand message, CancellationToken cancellationToken)
        {
            IEnumerable<Task> GetTasks()
            {
                foreach (var sessionId in FilterSessions(from.Id, type))
                {
                    if (message.Command != SendCommandType.Stop
                        && _participants.TryGetValue(sessionId, out var member)
                        && !CanFollow(member))
                    {
                        continue;
                    }

                    yield return _sessionManager.SendSyncPlayCommand(sessionId, message, cancellationToken);
                }
            }

            return Task.WhenAll(GetTasks());
        }

        /// <inheritdoc />
        public SendCommand NewSyncPlayCommand(SendCommandType type)
        {
            return new SendCommand(
                GroupId,
                PlayQueue.GetPlayingItemPlaylistId(),
                LastActivity,
                type,
                PositionTicks,
                DateTime.UtcNow);
        }

        /// <inheritdoc />
        public long SanitizePositionTicks(long? positionTicks)
        {
            var ticks = positionTicks ?? 0;
            // Nobody knows yet how long this address is, and 0 would send everybody back to the start
            if (RunTimeTicks <= 0 && IsPlayingLink())
            {
                return Math.Max(ticks, 0);
            }

            return Math.Clamp(ticks, 0, RunTimeTicks);
        }

        /// <inheritdoc />
        public void UpdatePing(SessionInfo session, long ping)
        {
            if (_participants.TryGetValue(session.Id, out GroupMember value))
            {
                value.Ping = Math.Clamp(ping, 0, MaxPing);
            }
        }

        /// <inheritdoc />
        public long GetHighestPing()
        {
            long max = long.MinValue;
            foreach (var session in _participants.Values)
            {
                max = Math.Max(max, session.Ping);
            }

            // A group with no participants has no ping to report. Returning long.MinValue would
            // overflow the callers that scale this value into ticks, so fall back to the default.
            return max == long.MinValue ? DefaultPing : max;
        }

        /// <inheritdoc />
        public void SetBuffering(SessionInfo session, bool isBuffering)
        {
            if (_participants.TryGetValue(session.Id, out GroupMember value))
            {
                value.IsBuffering = isBuffering;
                value.IsStarting &= isBuffering;
            }

            UpdateGroupWaitDeadline(false);
        }

        /// <inheritdoc />
        public void SetAllBuffering(bool isBuffering)
        {
            var hasAds = _links.TryGetValue(PlayQueue.GetPlayingItemId(), out var link) && link.HasAds;
            foreach (var session in _participants.Values)
            {
                session.IsLeftBehind = !isBuffering && (session.IsLeftBehind || session.IsBuffering);
                session.IsBuffering = isBuffering;
                session.IsStarting = isBuffering && hasAds;
                session.IsInAd &= !isBuffering;
            }

            // Resetting the status of every session starts a new waiting period.
            UpdateGroupWaitDeadline(isBuffering);
        }

        /// <inheritdoc />
        public bool IsBuffering() => _participants.Values.Any(IsWaitingFor);

        /// <inheritdoc />
        public bool SetPlayQueue(IReadOnlyList<Guid> playQueue, int playingItemPosition, long startPositionTicks)
        {
            // Ignore on empty queue or invalid item position.
            if (playQueue.Count == 0 || playingItemPosition >= playQueue.Count || playingItemPosition < 0)
            {
                return false;
            }

            // Check if participants can access the new playing queue.
            if (!AllUsersHaveAccessToQueue(playQueue))
            {
                return false;
            }

            PlayQueue.Reset();
            PlayQueue.SetPlaylist(playQueue);
            PlayQueue.SetPlayingItemByIndex(playingItemPosition);
            SignQueue();
            UpdateRunTime();
            PositionTicks = startPositionTicks;
            LastActivity = DateTime.UtcNow;

            return true;
        }

        /// <inheritdoc />
        public bool SetPlayingItem(Guid playlistItemId)
        {
            var itemFound = PlayQueue.SetPlayingItemByPlaylistId(playlistItemId);

            UpdateRunTime();
            RestartCurrentItem();

            return itemFound;
        }

        /// <inheritdoc />
        public void ClearPlayQueue(bool clearPlayingItem)
        {
            PlayQueue.ClearPlaylist(clearPlayingItem);
            if (clearPlayingItem)
            {
                RestartCurrentItem();
            }
        }

        /// <inheritdoc />
        public bool RemoveFromPlayQueue(IReadOnlyList<Guid> playlistItemIds)
        {
            var playingItemRemoved = PlayQueue.RemoveFromPlaylist(playlistItemIds);
            if (playingItemRemoved)
            {
                UpdateRunTime();
                RestartCurrentItem();
            }

            return playingItemRemoved;
        }

        /// <inheritdoc />
        public bool MoveItemInPlayQueue(Guid playlistItemId, int newIndex)
        {
            return PlayQueue.MovePlaylistItem(playlistItemId, newIndex);
        }

        /// <inheritdoc />
        public bool AddToPlayQueue(IReadOnlyList<Guid> newItems, GroupQueueMode mode)
        {
            // Ignore on empty list.
            if (newItems.Count == 0)
            {
                return false;
            }

            // Check if participants can access the new playing queue.
            if (!AllUsersHaveAccessToQueue(newItems))
            {
                return false;
            }

            if (mode.Equals(GroupQueueMode.QueueNext))
            {
                PlayQueue.QueueNext(newItems);
            }
            else
            {
                PlayQueue.Queue(newItems);
            }

            SignQueue();

            return true;
        }

        /// <inheritdoc />
        public void RestartCurrentItem()
        {
            PositionTicks = 0;
            LastActivity = DateTime.UtcNow;
        }

        /// <inheritdoc />
        public bool NextItemInQueue()
        {
            var update = PlayQueue.Next();
            if (update)
            {
                UpdateRunTime();
                RestartCurrentItem();
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        public bool PreviousItemInQueue()
        {
            var update = PlayQueue.Previous();
            if (update)
            {
                UpdateRunTime();
                RestartCurrentItem();
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        public void SetRepeatMode(GroupRepeatMode mode)
        {
            PlayQueue.SetRepeatMode(mode);
        }

        /// <inheritdoc />
        public void SetShuffleMode(GroupShuffleMode mode)
        {
            PlayQueue.SetShuffleMode(mode);
        }

        /// <inheritdoc />
        public PlayQueueUpdate GetPlayQueueUpdate(PlayQueueUpdateReason reason)
        {
            var startPositionTicks = PositionTicks;
            var isPlaying = _state.Type.Equals(GroupStateType.Playing);

            if (isPlaying)
            {
                var currentTime = DateTime.UtcNow;
                var elapsedTime = currentTime - LastActivity;
                // Elapsed time is negative if event happens
                // during the delay added to account for latency.
                // In this phase clients haven't started the playback yet.
                // In other words, LastActivity is in the future,
                // when playback unpause is supposed to happen.
                // Adjust ticks only if playback actually started.
                startPositionTicks += Math.Max(elapsedTime.Ticks, 0);
            }

            return new PlayQueueUpdate(
                reason,
                PlayQueue.LastChange,
                PlayQueue.GetPlaylist(),
                PlayQueue.PlayingItemIndex,
                startPositionTicks,
                isPlaying,
                PlayQueue.ShuffleMode,
                PlayQueue.RepeatMode);
        }

        /// <summary>
        /// Stops waiting for the members that have not reported ready and lets the rest of the
        /// group carry on. Does nothing until <see cref="GroupWaitDeadline"/> has passed.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal void HandleGroupWaitTimeout(CancellationToken cancellationToken)
        {
            var deadline = GroupWaitDeadline;
            if (deadline is null || deadline > Environment.TickCount64)
            {
                return;
            }

            GroupWaitDeadline = null;

            if (_state is not WaitingGroupState waitingState)
            {
                return;
            }

            var blockingSessions = _participantSessions
                .Values
                .Where(participant => _participants.TryGetValue(participant.Id, out var member) && IsWaitingFor(member))
                .ToList();

            if (blockingSessions.Count == 0)
            {
                return;
            }

            // The recovery below is broadcast to the whole group, so it does not matter which of
            // the sessions that kept the group waiting is the one acting on the group's behalf.
            var session = blockingSessions[0];

            _logger.LogWarning(
                "Group {GroupId} waited {Waited} ms for session(s) {SessionIds} to report ready, giving up.",
                GroupId.ToString(),
                Environment.TickCount64 - (_waitingSince ?? deadline.Value),
                string.Join(", ", blockingSessions.Select(participant => participant.Id)));

            if (waitingState.ResumePlaying)
            {
                // An unpause request in the waiting state means "start now, ignoring the sessions
                // that are not ready".
                var unpauseRequest = new UnpauseGroupRequest();
                waitingState.HandleRequest(unpauseRequest, this, GroupStateType.Waiting, session, cancellationToken);
                return;
            }

            // The members have been paused for the whole waiting period, so the playback position
            // stays where the wait started.
            SetAllBuffering(false);
            SetState(new PausedGroupState(_loggerFactory));

            var command = NewSyncPlayCommand(SendCommandType.Pause);
            SendCommand(session, SyncPlayBroadcastType.AllGroup, command, cancellationToken);

            var stateUpdate = new GroupStateUpdate(GroupStateType.Paused, PlaybackRequestType.Pause);
            var update = new SyncPlayStateUpdate(GroupId, stateUpdate);
            SendGroupUpdate(session, SyncPlayBroadcastType.AllGroup, update, cancellationToken);
        }

        private void UpdateGroupWaitDeadline(bool startNewWaitingPeriod)
        {
            if (_state.Type != GroupStateType.Waiting || !IsBuffering())
            {
                GroupWaitDeadline = null;
                _waitingSince = null;
                return;
            }

            // A running deadline covers the waiting period as a whole, so the sessions that keep
            // reporting buffering while they load must not push it back.
            if (_waitingSince is null || startNewWaitingPeriod)
            {
                _waitingSince = Environment.TickCount64;
            }

            var hasAd = _participants.Values.Any(member => member.IsInAd && IsWaitingFor(member));
            GroupWaitDeadline = _waitingSince + (hasAd ? Math.Max(AdWaitTimeout, GroupWaitTimeout) : GroupWaitTimeout);
        }
    }
}
