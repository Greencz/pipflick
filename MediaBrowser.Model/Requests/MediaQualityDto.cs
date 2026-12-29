using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// A quality people can choose.
/// </summary>
/// <param name="Quality">The quality.</param>
/// <param name="MegabytesPerMinute">How big a minute of film usually is.</param>
public record MediaQualityDto(MediaQuality Quality, double MegabytesPerMinute);
