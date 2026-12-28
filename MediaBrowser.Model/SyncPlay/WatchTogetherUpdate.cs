using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Tells a client that one of its groups changed, so it can ask for the new state.
/// </summary>
/// <param name="GroupId">The id of the group.</param>
public record WatchTogetherUpdate(Guid GroupId);
