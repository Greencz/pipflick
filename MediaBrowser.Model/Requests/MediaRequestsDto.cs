using System.Collections.Generic;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// Everything a user may see of what was asked for.
/// </summary>
/// <param name="IsAvailable">Whether anything can be asked for on this server.</param>
/// <param name="Items">What was asked for, the latest first. Administrators see everybody's.</param>
public record MediaRequestsDto(bool IsAvailable, IReadOnlyList<MediaRequestDto> Items);
