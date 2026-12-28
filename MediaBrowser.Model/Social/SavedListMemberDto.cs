using System;

namespace MediaBrowser.Model.Social;

/// <summary>
/// Somebody who sees and fills a list.
/// </summary>
/// <param name="UserId">The id of the user.</param>
/// <param name="Name">The name of the user.</param>
/// <param name="IsOwner">Whether this person made the list.</param>
public record SavedListMemberDto(Guid UserId, string Name, bool IsOwner);
