using System;

namespace MediaBrowser.Model.Notifications;

/// <summary>
/// A browser that shows messages while the app is closed.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Name">How it is called.</param>
/// <param name="IsThis">Whether it is the device that asks.</param>
/// <param name="DateAdded">When it was added.</param>
/// <param name="DateLastSeen">When the app was last opened on it.</param>
public record PushDeviceDto(Guid Id, string Name, bool IsThis, DateTime DateAdded, DateTime DateLastSeen);
