using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// How requests are treated, and how much room there is.
/// </summary>
/// <param name="NeedsApproval">Whether an administrator has to say yes first.</param>
/// <param name="KeepFreeGigabytes">How many gigabytes have to stay free.</param>
/// <param name="Disks">The room Radarr and Sonarr report.</param>
/// <param name="Qualities">The qualities people can choose.</param>
/// <param name="UsualQuality">The one that is chosen unless somebody changes it.</param>
/// <param name="Sizes">How much a minute takes in every quality there is. Empty when nobody knows.</param>
public record MediaRequestsSettingsDto(bool NeedsApproval, int KeepFreeGigabytes, IReadOnlyList<MediaDiskDto> Disks, IReadOnlyList<MediaQuality> Qualities, MediaQuality UsualQuality, IReadOnlyList<MediaQualityDto> Sizes);
