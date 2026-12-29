using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.SyncPlay;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// Titles that a group could watch, and who may see them.
/// </summary>
public partial class WatchTogetherManager
{
    private static string GetItemName(BaseItem item) => item is Episode episode ? $"{episode.SeriesName}: {episode.Name}" : item.Name;

    private static string GetLinkTitle(string url, string? title)
    {
        var name = string.IsNullOrWhiteSpace(title) ? new Uri(url).Host : title.Trim();
        return name.Length > WatchGroupLink.MaxTitleLength ? name[..WatchGroupLink.MaxTitleLength] : name;
    }

    private static bool IsSame(WatchPick pick, WatchPickRequest request)
        => request.ItemId is { } id ? pick.ItemId.Equals(id) : pick.ItemId is null && pick.Url == request.Url;

    private static void Fill(WatchPick pick, WatchPickRequest request)
    {
        var isLink = request.ItemId is null && request.Url is not null;
        pick.ItemId = request.ItemId;
        pick.Url = isLink ? request.Url : null;
        pick.LinkKind = isLink ? request.LinkKind : null;
        pick.LinkTitle = isLink ? GetLinkTitle(request.Url!, request.LinkTitle) : null;
        pick.LinkRunTimeTicks = isLink && IsRunTime(request.LinkRunTimeTicks) ? request.LinkRunTimeTicks : null;
    }

    private BaseItem? GetVisibleItem(Guid itemId, Guid userId)
        => _libraryManager.GetItemById(itemId) is { } item
            && _userManager.GetUserById(userId) is { } user
            && item.IsVisibleStandalone(user)
            ? item
            : null;

    /// <summary>
    /// Whether a user can suggest something at all. Something they may not see does not exist for them.
    /// </summary>
    private bool CanSuggest(WatchPickRequest request, Guid userId)
        => request.ItemId is { } itemId
            ? GetVisibleItem(itemId, userId) is Video or Series or Season
            : WatchLinkAddress.IsAllowed(request.Url);

    /// <summary>
    /// Whether everybody of these may watch it. An account that is switched off does not count.
    /// </summary>
    private bool CanAllWatch(Guid? itemId, IEnumerable<WatchGroupMember> members)
        => itemId is not { } id
            || (_libraryManager.GetItemById(id) is { } item
                && members
                    .Select(member => _userManager.GetUserById(member.UserId))
                    .All(user => user is null || user.HasPermission(PermissionKind.IsDisabled) || item.IsVisibleStandalone(user)));

    /// <summary>
    /// Describes something to a user, or gives null when it is gone or they may not see it.
    /// </summary>
    private WatchPickDto? ToDto(WatchPick pick, Guid userId)
    {
        if (pick.ItemId is { } itemId)
        {
            return GetVisibleItem(itemId, userId) is { } item ? new WatchPickDto(item.Id, GetItemName(item), null, item.RunTimeTicks) : null;
        }

        return pick.Url is { } url
            ? new WatchPickDto(null, pick.LinkTitle ?? string.Empty, new WatchLinkDto(Guid.Empty, url, pick.LinkKind ?? WatchLinkKind.File, pick.LinkTitle ?? string.Empty, pick.LinkRunTimeTicks, Guid.Empty), pick.LinkRunTimeTicks)
            : null;
    }
}
