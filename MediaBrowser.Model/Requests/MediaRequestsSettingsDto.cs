using System.Collections.Generic;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// How requests are treated, and how much room there is.
/// </summary>
/// <param name="NeedsApproval">Whether an administrator has to say yes first.</param>
/// <param name="KeepFreeGigabytes">How many gigabytes have to stay free.</param>
/// <param name="Disks">The room Radarr and Sonarr report.</param>
public record MediaRequestsSettingsDto(bool NeedsApproval, int KeepFreeGigabytes, IReadOnlyList<MediaDiskDto> Disks);
