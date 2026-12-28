using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Tells a client that one of its groups changed, so it can ask for the new state, or where somebody is in the film.
/// </summary>
/// <param name="GroupId">The id of the group.</param>
/// <param name="Status">Where a device is, or null when the group itself changed.</param>
public record WatchTogetherUpdate(Guid GroupId, WatchStatusDto? Status = null);
