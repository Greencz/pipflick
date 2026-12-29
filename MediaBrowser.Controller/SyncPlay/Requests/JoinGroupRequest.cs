using System;
using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.SyncPlay.Requests
{
    /// <summary>
    /// Class JoinGroupRequest.
    /// </summary>
    public class JoinGroupRequest : ISyncPlayRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="JoinGroupRequest"/> class.
        /// </summary>
        /// <param name="groupId">The identifier of the group to join.</param>
        public JoinGroupRequest(Guid groupId)
        {
            GroupId = groupId;
        }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The identifier of the group to join.</value>
        public Guid GroupId { get; }

        /// <summary>
        /// Gets a value indicating whether the app can play addresses from the internet.
        /// </summary>
        /// <value><c>true</c> for our own web client.</value>
        public bool CanPlayLinks { get; init; }

        /// <summary>
        /// Gets the tab of the browser that wants to watch.
        /// </summary>
        /// <value>The name of the tab, or null for apps without tabs.</value>
        public string? Tab { get; init; }

        /// <inheritdoc />
        public RequestType Type { get; } = RequestType.JoinGroup;
    }
}
