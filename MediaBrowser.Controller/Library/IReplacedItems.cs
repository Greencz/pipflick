using System;
using MediaBrowser.Controller.Entities;

namespace MediaBrowser.Controller.Library;

/// <summary>
/// Knows where a film or an episode went when a better file took the place of the old one. To the library that is a new item.
/// </summary>
public interface IReplacedItems
{
    /// <summary>
    /// Gets what is here instead of an item.
    /// </summary>
    /// <param name="itemId">The item that may be gone.</param>
    /// <returns>Whether the item is gone, and what is here instead, if that is known already.</returns>
    (bool IsGone, BaseItem? Item) Find(Guid itemId);
}
