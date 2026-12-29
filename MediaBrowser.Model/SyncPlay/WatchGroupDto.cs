using System;
using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// People who watch together, as one of them sees it.
/// </summary>
public class WatchGroupDto
{
    /// <summary>
    /// Gets or sets the id of the group.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name somebody gave the group.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets what happens when somebody falls behind.
    /// </summary>
    public WatchGroupBehindMode BehindMode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the current user has joined. Otherwise this is an invitation.
    /// </summary>
    public bool IsJoined { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the current user was invited a short time ago and has not joined yet.
    /// </summary>
    public bool IsNewInvitation { get; set; }

    /// <summary>
    /// Gets or sets who invited the current user.
    /// </summary>
    public string? InvitedBy { get; set; }

    /// <summary>
    /// Gets or sets the members.
    /// </summary>
    public IReadOnlyList<WatchGroupMemberDto> Members { get; set; } = [];

    /// <summary>
    /// Gets or sets the id of what the group is watching or watched last.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets the title of what the group is watching or watched last.
    /// </summary>
    public string? ItemName { get; set; }

    /// <summary>
    /// Gets or sets where the group is.
    /// </summary>
    public long PositionTicks { get; set; }

    /// <summary>
    /// Gets or sets the length of the item.
    /// </summary>
    public long RunTimeTicks { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether somebody is watching right now.
    /// </summary>
    public bool IsLive { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the group is paused.
    /// </summary>
    public bool IsPaused { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the item is an address from the internet, not something from the library.
    /// </summary>
    public bool IsLink { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether an invitation with a code to this group still works.
    /// </summary>
    public bool HasInvitation { get; set; }

    /// <summary>
    /// Gets or sets how many titles the group is choosing from.
    /// </summary>
    public int SuggestionCount { get; set; }

    /// <summary>
    /// Gets or sets when the group meets next, or null.
    /// </summary>
    public WatchPlanDto? Plan { get; set; }
}
