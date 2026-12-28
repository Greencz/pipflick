using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// A chat message of a group.
/// </summary>
/// <param name="Id">The id. Later messages have higher ones.</param>
/// <param name="UserId">The id of the user who wrote it.</param>
/// <param name="Name">The name of the user who wrote it.</param>
/// <param name="Text">The text, to be shown as it is and never as HTML.</param>
/// <param name="DateCreated">When it was sent.</param>
public record WatchMessageDto(long Id, Guid UserId, string Name, string Text, DateTime DateCreated);
