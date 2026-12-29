#nullable disable

using System;
using System.Collections.Generic;
using System.Threading;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.SyncPlay
{
    /// <summary>
    /// Interface ISyncPlayManager.
    /// </summary>
    public interface ISyncPlayManager
    {
        /// <summary>
        /// Raised when a lasting group changed. Handlers run while the group is locked and have to be quick.
        /// </summary>
        event EventHandler<WatchGroupSnapshot> WatchGroupChanged;

        /// <summary>
        /// Creates a new group.
        /// </summary>
        /// <param name="session">The session that's creating the group.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The newly created group.</returns>
        GroupInfoDto NewGroup(SessionInfo session, NewGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Adds the session to a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void JoinGroup(SessionInfo session, JoinGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Removes the session from a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void LeaveGroup(SessionInfo session, LeaveGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Gets list of available groups for a session.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <returns>The list of available groups.</returns>
        List<GroupInfoDto> ListGroups(SessionInfo session, ListGroupsRequest request);

        /// <summary>
        /// Gets available groups for a session by id.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="groupId">The group id.</param>
        /// <returns>The groups or null.</returns>
        GroupInfoDto GetGroup(SessionInfo session, Guid groupId);

        /// <summary>
        /// Handle a request by a session in a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void HandleRequest(SessionInfo session, IGroupPlaybackRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Checks whether a user has an active session using SyncPlay.
        /// </summary>
        /// <param name="userId">The user identifier to check.</param>
        /// <returns><c>true</c> if the user is using SyncPlay; <c>false</c> otherwise.</returns>
        bool IsUserActive(Guid userId);

        /// <summary>
        /// Adds a session to a lasting group, which continues where it was if nobody is in it.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="setup">The group.</param>
        /// <param name="tab">The tab of the browser that watches from now on, or null for apps without tabs.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void ConnectWatchGroup(SessionInfo session, WatchGroupSetup setup, string tab, CancellationToken cancellationToken);

        /// <summary>
        /// Applies new settings to a lasting group, if somebody is in it.
        /// </summary>
        /// <param name="setup">The group.</param>
        void UpdateWatchGroup(WatchGroupSetup setup);

        /// <summary>
        /// Gives the groups the new file of a film whose old one is gone. Those who watch it go on where they are.
        /// </summary>
        /// <param name="oldId">The item that is gone.</param>
        /// <param name="newId">The item that is here instead.</param>
        void ReplaceItem(Guid oldId, Guid newId);

        /// <summary>
        /// Gets what a lasting group is doing right now.
        /// </summary>
        /// <param name="groupId">The id of the group.</param>
        /// <returns>The snapshot, or null when nobody is in it.</returns>
        WatchGroupSnapshot GetWatchGroup(Guid groupId);

        /// <summary>
        /// Gets the lasting group a session is in.
        /// </summary>
        /// <param name="sessionId">The id of the session.</param>
        /// <returns>The id of the group, or null.</returns>
        Guid? GetWatchGroupId(string sessionId);
    }
}
