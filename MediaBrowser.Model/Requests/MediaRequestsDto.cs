using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// Everything a user may see of what was asked for.
/// </summary>
/// <param name="IsAvailable">Whether anything can be asked for on this server.</param>
/// <param name="Kinds">Whether films, series or both can be asked for.</param>
/// <param name="NeedsApproval">Whether an administrator has to say yes first.</param>
/// <param name="Items">What was asked for, the latest first. Everybody sees their own and what friends wait for, administrators see all.</param>
public record MediaRequestsDto(bool IsAvailable, IReadOnlyList<MediaRequestKind> Kinds, bool NeedsApproval, IReadOnlyList<MediaRequestDto> Items);
