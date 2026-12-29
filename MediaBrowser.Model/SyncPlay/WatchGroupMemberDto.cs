using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Somebody in a <see cref="WatchGroupDto"/>.
/// </summary>
public class WatchGroupMemberDto
{
    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the name of the user.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the number of the colour this person has in the group.
    /// </summary>
    public int Color { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the person said yes to the invitation.
    /// </summary>
    public bool IsJoined { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the person is watching with the group right now.
    /// </summary>
    public bool IsConnected { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the others stand still until this person is ready.
    /// </summary>
    public bool IsWaitedFor { get; set; }
}
