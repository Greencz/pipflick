using System.Collections.Generic;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// What could be asked for.
/// </summary>
/// <param name="Items">The films and series, the best match first.</param>
/// <param name="IsAvailable">Whether anything can be asked for on this server.</param>
/// <param name="IsIncomplete">Whether one of the connected apps did not answer.</param>
public record MediaSearchDto(IReadOnlyList<MediaSearchItemDto> Items, bool IsAvailable, bool IsIncomplete);
