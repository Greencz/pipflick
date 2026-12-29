using System;

namespace MediaBrowser.Model.SyncPlay
{
    /// <summary>
    /// Class QueueItem.
    /// </summary>
    public class SyncPlayQueueItem
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SyncPlayQueueItem"/> class.
        /// </summary>
        /// <param name="itemId">The item identifier.</param>
        public SyncPlayQueueItem(Guid itemId)
        {
            ItemId = itemId;
        }

        /// <summary>
        /// Gets or sets the item identifier. It changes when a better file takes the place of the old one.
        /// </summary>
        /// <value>The item identifier.</value>
        public Guid ItemId { get; set; }

        /// <summary>
        /// Gets the playlist identifier of the item.
        /// </summary>
        /// <value>The playlist identifier of the item.</value>
        public Guid PlaylistItemId { get; } = Guid.NewGuid();

        /// <summary>
        /// Gets or sets the identifier of the user who added the item.
        /// </summary>
        /// <value>The user identifier, if it is known.</value>
        public Guid? AddedBy { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the item is an address from the internet, not something from the library.
        /// </summary>
        /// <value><c>true</c> if the identifier belongs to an address of the group.</value>
        public bool IsLink { get; set; }
    }
}
