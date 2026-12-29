using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Requests;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// What was asked for, the way one user may see it.
/// </summary>
internal sealed record Wishes(
    Guid UserId,
    bool IsAdministrator,
    IReadOnlyList<MediaRequest> All,
    IReadOnlySet<Guid> OfFriends,
    IReadOnlyDictionary<Guid, string> Names,
    Func<MediaRequest, MediaRequestProblem> GetProblem,
    IReadOnlyDictionary<MediaRequestKind, IReadOnlyDictionary<int, int>> Progress)
{
    /// <summary>
    /// Describes something that could be asked for.
    /// </summary>
    /// <param name="media">The film or series.</param>
    /// <param name="itemId">Its place in the library, or null.</param>
    /// <param name="seasonsHere">How many of its seasons are in the library.</param>
    /// <param name="dateOut">When it comes out, or null.</param>
    /// <returns>What to show.</returns>
    public MediaSearchItemDto Describe(FoundMedia media, Guid? itemId, int seasonsHere, DateTime? dateOut)
    {
        var same = All.Where(i => i.Kind == media.Kind && i.ExternalId == media.ExternalId).ToList();
        var mine = same.FirstOrDefault(i => i.UserId.Equals(UserId) && MediaRequests.GetState(i) != MediaRequestState.Arrived);
        var state = mine is null ? MediaRequestState.None : MediaRequests.GetState(mine);
        var others = same.Where(i => !i.UserId.Equals(UserId) && MediaRequests.GetState(i) is MediaRequestState.Waiting or MediaRequestState.OnItsWay).ToList();
        var shown = others.Where(i => IsAdministrator || OfFriends.Contains(i.Id)).ToList();

        // When somebody keeps it to themselves, nobody finds out here either
        var isSecret = others.Count > shown.Count;
        var isComing = itemId is null
            && (state == MediaRequestState.OnItsWay || shown.Any(i => MediaRequests.GetState(i) == MediaRequestState.OnItsWay) || (media.IsOnItsWay && !isSecret));
        return new MediaSearchItemDto(
            media.Kind,
            media.ExternalId,
            media.Title,
            media.Year,
            media.Overview,
            media.PosterUrl,
            media.Seasons.Count,
            seasonsHere,
            itemId,
            state,
            isComing,
            shown.Select(i => Names.GetValueOrDefault(i.UserId) ?? string.Empty).Where(i => i.Length > 0).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
            isComing && Progress[media.Kind].TryGetValue(media.ExternalId, out var percent) ? percent : null,
            dateOut,
            mine is null ? MediaRequestProblem.None : GetProblem(mine),
            media.Rating);
    }
}
