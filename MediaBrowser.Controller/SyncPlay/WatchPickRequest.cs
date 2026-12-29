using System;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Controller.SyncPlay;

/// <summary>
/// Something a member wants the group to watch: a title from the library, or an address.
/// </summary>
/// <param name="ItemId">The id of the library item, or null for an address.</param>
/// <param name="Url">The address, or null for a library item.</param>
/// <param name="LinkKind">What plays the address.</param>
/// <param name="LinkTitle">The title of the address.</param>
/// <param name="LinkRunTimeTicks">The running time of the address, if the browser knows it.</param>
public record WatchPickRequest(
    Guid? ItemId,
    string? Url = null,
    WatchLinkKind LinkKind = WatchLinkKind.File,
    string? LinkTitle = null,
    long? LinkRunTimeTicks = null);
