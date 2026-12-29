using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Something to watch: a title from the library, or an address from the internet.
/// </summary>
/// <param name="ItemId">The id of the library item, or null for an address.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Link">The address, or null for a library item. Its id is empty until it stands in a queue.</param>
/// <param name="RunTimeTicks">The running time, if it is known.</param>
public record WatchPickDto(Guid? ItemId, string Name, WatchLinkDto? Link, long? RunTimeTicks);
