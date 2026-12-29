using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// What somebody sees who opened an invitation.
/// </summary>
/// <param name="InvitedBy">The name of the user who made it.</param>
/// <param name="Group">The group.</param>
/// <param name="CanWatch">Whether the user may see everything the group is watching right now.</param>
/// <param name="DateExpires">When it stops working.</param>
public record WatchInvitationPreviewDto(string InvitedBy, WatchGroupDto Group, bool CanWatch, DateTime DateExpires);
