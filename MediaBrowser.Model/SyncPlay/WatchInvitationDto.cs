using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// An invitation to a group that still works, as its members see it. Its code is not known any more.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="CreatedBy">The id of the user who made it.</param>
/// <param name="CreatedByName">The name of the user who made it.</param>
/// <param name="DateExpires">When it stops working.</param>
public record WatchInvitationDto(Guid Id, Guid CreatedBy, string CreatedByName, DateTime DateExpires);
