using System;
using System.ComponentModel.DataAnnotations;
using MediaBrowser.Model.SyncPlay;

namespace Jellyfin.Api.Models.WatchTogetherDtos;

/// <summary>
/// Where this device is in the film.
/// </summary>
public class WatchTogetherStatusDto
{
    /// <summary>
    /// Gets or sets a random name, which tells this device from another one of the same user.
    /// </summary>
    [MaxLength(64)]
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the position in the film.
    /// </summary>
    [Range(0, long.MaxValue)]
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
    /// Gets or sets a value indicating whether the device is behind the group.
    /// </summary>
    public bool IsBehind { get; set; }

    /// <summary>
    /// Gets or sets how many seconds of the film are already on the device.
    /// </summary>
    [Range(0, double.MaxValue)]
    public double BufferedSeconds { get; set; }

    /// <summary>
    /// Gets or sets the part of the film the device waits for, when that is not where it is. After a jump
    /// it stays where it was until the new part arrives.
    /// </summary>
    public long? WaitsForTicks { get; set; }

    /// <summary>
    /// Gets or sets what holds the device up, when the player itself knows it.
    /// </summary>
    [EnumDataType(typeof(WatchDelayReason))]
    public WatchDelayReason? Reason { get; set; }
}
