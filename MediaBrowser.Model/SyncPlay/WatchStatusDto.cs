using System;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Where one device of a group is in the film.
/// </summary>
public class WatchStatusDto
{
    /// <summary>
    /// Gets or sets what the device calls itself, somebody can watch on two devices.
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the id of the user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the name of the device.
    /// </summary>
    public string? DeviceName { get; set; }

    /// <summary>
    /// Gets or sets the position in the film.
    /// </summary>
    public long PositionTicks { get; set; }

    /// <summary>
    /// Gets or sets the server time at which the device was there.
    /// </summary>
    public DateTime When { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the film is running rather than paused.
    /// </summary>
    public bool IsPlaying { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the picture stands still although it should not.
    /// </summary>
    public bool IsStalled { get; set; }

    /// <summary>
    /// Gets or sets what holds the device up.
    /// </summary>
    public WatchDelayReason Reason { get; set; }
}
