using System;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// An address from the internet a group watches.
/// </summary>
/// <param name="Id">The id, which stands in the queue.</param>
/// <param name="Url">The address.</param>
/// <param name="Kind">What plays it.</param>
/// <param name="Title">The title.</param>
/// <param name="RunTimeTicks">The running time, when a browser has reported it.</param>
/// <param name="AddedBy">The id of the user who added it.</param>
public record WatchLinkDto(Guid Id, string Url, WatchLinkKind Kind, string Title, long? RunTimeTicks, Guid AddedBy);
