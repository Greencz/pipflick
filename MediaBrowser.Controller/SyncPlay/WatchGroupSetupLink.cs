using System;

namespace MediaBrowser.Controller.SyncPlay;

/// <summary>
/// What a live group has to know about an address it can play.
/// </summary>
/// <param name="Id">The id that stands in the queue.</param>
/// <param name="RunTimeTicks">The running time, if it is known.</param>
/// <param name="HasAds">Whether an advertisement can come before or inside of it.</param>
/// <param name="AddedBy">The id of the user who added it.</param>
public record WatchGroupSetupLink(Guid Id, long? RunTimeTicks, bool HasAds, Guid AddedBy);
