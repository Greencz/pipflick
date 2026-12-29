using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// The qualities people can choose, and how long they take.
/// </summary>
/// <param name="Qualities">The qualities, the smallest first.</param>
/// <param name="Usual">The one that is chosen unless somebody changes it.</param>
/// <param name="MegabytesPerSecond">How quickly earlier downloads came, or null when there were none.</param>
/// <param name="Current">The quality a title has or is coming in, or null when that is not known.</param>
/// <param name="CanChange">Whether you can have the title in another quality.</param>
public record MediaQualitiesDto(
    IReadOnlyList<MediaQualityDto> Qualities,
    MediaQuality Usual,
    double? MegabytesPerSecond,
    MediaQuality? Current = null,
    bool CanChange = false);
