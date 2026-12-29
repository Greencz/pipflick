using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// An invitation that was just made. This is the only time its code is told.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Code">The secret that belongs into the address.</param>
/// <param name="DateExpires">When it stops working.</param>
public record WatchNewInvitationDto(Guid Id, string Code, DateTime DateExpires);
