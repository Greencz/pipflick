using System;
using System.Collections.Generic;
using MediaBrowser.Model.Requests;

namespace MediaBrowser.Model.Social;

/// <summary>
/// A list of films and series.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Name">The name, or null to call it after the people in it.</param>
/// <param name="IsOwner">Whether you decide about its name and people.</param>
/// <param name="Members">Everybody who sees and fills it.</param>
/// <param name="ItemIds">What is in it, the latest first.</param>
/// <param name="Wishes">What should be in it but is not here yet, the latest first.</param>
public record SavedListDto(Guid Id, string? Name, bool IsOwner, IReadOnlyList<SavedListMemberDto> Members, IReadOnlyList<Guid> ItemIds, IReadOnlyList<MediaTitleDto> Wishes);
