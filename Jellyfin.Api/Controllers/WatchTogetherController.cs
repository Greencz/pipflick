using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.WatchTogetherDtos;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.SyncPlay;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Groups of people who watch together. The playback itself goes through <see cref="SyncPlayController"/>.
/// </summary>
[Authorize(Policy = Policies.SyncPlayHasAccess)]
public class WatchTogetherController : BaseJellyfinApiController
{
    private readonly IWatchTogetherManager _watchTogetherManager;
    private readonly ISessionManager _sessionManager;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchTogetherController"/> class.
    /// </summary>
    /// <param name="watchTogetherManager">Instance of the <see cref="IWatchTogetherManager"/> interface.</param>
    /// <param name="sessionManager">Instance of the <see cref="ISessionManager"/> interface.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    public WatchTogetherController(IWatchTogetherManager watchTogetherManager, ISessionManager sessionManager, IUserManager userManager)
    {
        _watchTogetherManager = watchTogetherManager;
        _sessionManager = sessionManager;
        _userManager = userManager;
    }

    /// <summary>
    /// Gets your groups and invitations.
    /// </summary>
    /// <response code="200">Groups returned.</response>
    /// <returns>The groups, most recent first.</returns>
    [HttpGet("Groups")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<WatchGroupDto>>> GetWatchGroups()
        => Ok((await _watchTogetherManager.GetGroupsAsync(User.GetUserId()).ConfigureAwait(false)).AsEnumerable());

    /// <summary>
    /// Gets the people you can ask to watch together.
    /// </summary>
    /// <response code="200">People returned.</response>
    /// <returns>The people, those with the app open first.</returns>
    [HttpGet("People")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IEnumerable<WatchPersonDto>> GetWatchPeople()
        => Ok(_watchTogetherManager.GetPeople(User.GetUserId()).AsEnumerable());

    /// <summary>
    /// Makes a group, or finds the one these people already have.
    /// </summary>
    /// <param name="request">The people to invite.</param>
    /// <response code="200">Group returned.</response>
    /// <returns>The group.</returns>
    [HttpPost("Groups")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<WatchGroupDto>> CreateWatchGroup([FromBody, Required] WatchTogetherPeopleDto request)
        => Ok(await _watchTogetherManager.CreateGroupAsync(User.GetUserId(), request.UserIds).ConfigureAwait(false));

    /// <summary>
    /// Changes the settings of a group.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="request">The settings.</param>
    /// <response code="204">Settings saved.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Groups/{groupId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UpdateWatchGroup([FromRoute, Required] Guid groupId, [FromBody, Required] WatchTogetherSettingsDto request)
        => Answer(await _watchTogetherManager.UpdateGroupAsync(User.GetUserId(), groupId, request.Name, request.BehindMode).ConfigureAwait(false));

    /// <summary>
    /// Invites more people to a group.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="request">The people to invite.</param>
    /// <response code="204">People invited.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Groups/{groupId}/Invite")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> InviteToWatchGroup([FromRoute, Required] Guid groupId, [FromBody, Required] WatchTogetherPeopleDto request)
        => Answer(await _watchTogetherManager.InviteAsync(User.GetUserId(), groupId, request.UserIds).ConfigureAwait(false));

    /// <summary>
    /// Starts watching with a group on this device, and accepts the invitation if there is one.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="resume">Whether to continue what the group watched last, if nobody is watching.</param>
    /// <response code="204">Connected.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Groups/{groupId}/Connect")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ConnectToWatchGroup([FromRoute, Required] Guid groupId, [FromQuery] bool resume = true)
    {
        var session = await RequestHelpers.GetSession(_sessionManager, _userManager, HttpContext).ConfigureAwait(false);
        return Answer(await _watchTogetherManager.ConnectAsync(session, groupId, resume).ConfigureAwait(false));
    }

    /// <summary>
    /// Leaves a group for good, or declines the invitation.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <response code="204">Left the group.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Groups/{groupId}/Leave")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> LeaveWatchGroup([FromRoute, Required] Guid groupId)
        => Answer(await _watchTogetherManager.LeaveAsync(User.GetUserId(), groupId).ConfigureAwait(false));

    /// <summary>
    /// Gets the chat of a group.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="beforeId">Only messages older than this one.</param>
    /// <param name="limit">How many messages at most.</param>
    /// <response code="200">Messages returned.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <returns>The messages, oldest first.</returns>
    [HttpGet("Groups/{groupId}/Messages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<WatchMessageDto>>> GetWatchMessages([FromRoute, Required] Guid groupId, [FromQuery] long? beforeId, [FromQuery] int limit = 50)
        => await _watchTogetherManager.GetMessagesAsync(User.GetUserId(), groupId, beforeId, limit).ConfigureAwait(false) is { } messages
            ? Ok(messages.AsEnumerable())
            : NotFound();

    /// <summary>
    /// Writes in the chat of a group.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="request">The message.</param>
    /// <response code="200">Message sent.</response>
    /// <response code="400">There is nothing in the message.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <returns>The message as the others see it.</returns>
    [HttpPost("Groups/{groupId}/Messages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WatchMessageDto>> SendWatchMessage([FromRoute, Required] Guid groupId, [FromBody, Required] WatchTogetherMessageDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return BadRequest();
        }

        return await _watchTogetherManager.SendMessageAsync(User.GetUserId(), groupId, request.Text).ConfigureAwait(false) is { } message
            ? message
            : NotFound();
    }

    /// <summary>
    /// Tells the others who are watching where this device is in the film.
    /// </summary>
    /// <param name="request">Where it is.</param>
    /// <response code="204">Passed on.</response>
    /// <response code="404">This device is not watching with a group.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ReportWatchStatus([FromBody, Required] WatchTogetherStatusDto request)
    {
        var session = await RequestHelpers.GetSession(_sessionManager, _userManager, HttpContext).ConfigureAwait(false);
        var status = new WatchStatusDto
        {
            Key = request.Key,
            PositionTicks = request.PositionTicks,
            When = request.When.ToUniversalTime(),
            IsPlaying = request.IsPlaying,
            IsStalled = request.IsStalled
        };
        return Answer(await _watchTogetherManager.ReportStatusAsync(session, status, request.IsBehind, request.BufferedSeconds, request.WaitsForTicks, request.Reason).ConfigureAwait(false));
    }

    /// <summary>
    /// Gets the addresses a group can play.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <response code="200">Addresses returned.</response>
    /// <response code="404">The user is not in this group.</response>
    /// <returns>The addresses.</returns>
    [HttpGet("Groups/{groupId}/Links")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<WatchLinkDto>>> GetWatchLinks([FromRoute, Required] Guid groupId)
        => await _watchTogetherManager.GetLinksAsync(User.GetUserId(), groupId).ConfigureAwait(false) is { } links
            ? Ok(links.AsEnumerable())
            : NotFound();

    /// <summary>
    /// Writes down an address, so that its id can go into the queue of the group. The server never opens it.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="request">The address.</param>
    /// <response code="200">Address added.</response>
    /// <response code="400">This is not a web address.</response>
    /// <response code="404">The user is not in this group, or it has too many addresses.</response>
    /// <returns>The address with its id.</returns>
    [HttpPost("Groups/{groupId}/Links")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WatchLinkDto>> AddWatchLink([FromRoute, Required] Guid groupId, [FromBody, Required] WatchTogetherLinkDto request)
    {
        if (!WatchLinkAddress.IsAllowed(request.Url))
        {
            return BadRequest();
        }

        return await _watchTogetherManager.AddLinkAsync(User.GetUserId(), groupId, request.Url, request.Kind, request.Title, request.RunTimeTicks).ConfigureAwait(false) is { } link
            ? link
            : NotFound();
    }

    /// <summary>
    /// Fills in how long an address is, if nobody did yet.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="linkId">The id of the address.</param>
    /// <param name="request">The running time.</param>
    /// <response code="204">Noted.</response>
    /// <response code="404">The user is not in this group.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Groups/{groupId}/Links/{linkId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> SetWatchLinkRunTime([FromRoute, Required] Guid groupId, [FromRoute, Required] Guid linkId, [FromBody, Required] WatchTogetherRunTimeDto request)
        => Answer(await _watchTogetherManager.SetLinkRunTimeAsync(User.GetUserId(), groupId, linkId, request.RunTimeTicks).ConfigureAwait(false));

    /// <summary>
    /// Gets the invitations to a group that still work. Their codes are not known any more.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <response code="200">Invitations returned.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <returns>The invitations, oldest first.</returns>
    [HttpGet("Groups/{groupId}/Invitations")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<WatchInvitationDto>>> GetWatchInvitations([FromRoute, Required] Guid groupId)
        => await _watchTogetherManager.GetInvitationsAsync(User.GetUserId(), groupId).ConfigureAwait(false) is { } invitations
            ? Ok(invitations.AsEnumerable())
            : NotFound();

    /// <summary>
    /// Makes an invitation with a code, for people with an account who are not among your friends.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <response code="200">Invitation made. Its code is only told this once.</response>
    /// <response code="404">You are not in such a group.</response>
    /// <response code="409">The group has too many invitations.</response>
    /// <returns>The invitation with its code.</returns>
    [HttpPost("Groups/{groupId}/Invitations")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WatchNewInvitationDto>> CreateWatchInvitation([FromRoute, Required] Guid groupId)
    {
        var (result, invitation) = await _watchTogetherManager.CreateInvitationAsync(User.GetUserId(), groupId).ConfigureAwait(false);
        return result == WatchInvitationResult.Ok ? invitation! : Refuse(result);
    }

    /// <summary>
    /// Switches an invitation off.
    /// </summary>
    /// <param name="groupId">The id of the group.</param>
    /// <param name="invitationId">The id of the invitation.</param>
    /// <response code="204">It does not work any more.</response>
    /// <response code="404">There is no such invitation, or you are not in the group.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpDelete("Groups/{groupId}/Invitations/{invitationId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveWatchInvitation([FromRoute, Required] Guid groupId, [FromRoute, Required] Guid invitationId)
        => Answer(await _watchTogetherManager.RemoveInvitationAsync(User.GetUserId(), groupId, invitationId).ConfigureAwait(false));

    /// <summary>
    /// Tells what an invitation is about, without joining.
    /// </summary>
    /// <param name="request">The code.</param>
    /// <response code="200">Invitation returned.</response>
    /// <response code="404">It does not work, for whatever reason.</response>
    /// <response code="429">Too many wrong codes.</response>
    /// <returns>Who invites to what.</returns>
    [HttpPost("Invitations/Open")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<WatchInvitationPreviewDto>> OpenWatchInvitation([FromBody, Required] WatchTogetherInvitationDto request)
    {
        var (result, preview) = await _watchTogetherManager.OpenInvitationAsync(User.GetUserId(), request.Code).ConfigureAwait(false);
        return result == WatchInvitationResult.Ok ? preview! : Refuse(result);
    }

    /// <summary>
    /// Joins a group with an invitation.
    /// </summary>
    /// <param name="request">The code.</param>
    /// <response code="200">You are in the group.</response>
    /// <response code="404">It does not work, for whatever reason.</response>
    /// <response code="409">You may not see what the group is watching.</response>
    /// <response code="429">Too many wrong codes.</response>
    /// <returns>The group.</returns>
    [HttpPost("Invitations/Join")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<WatchGroupDto>> JoinWatchInvitation([FromBody, Required] WatchTogetherInvitationDto request)
    {
        var (result, group) = await _watchTogetherManager.JoinInvitationAsync(User.GetUserId(), request.Code).ConfigureAwait(false);
        return result == WatchInvitationResult.Ok ? group! : Refuse(result);
    }

    /// <summary>
    /// Shows a reaction to everybody who is watching with the group of this device.
    /// </summary>
    /// <param name="request">The reaction.</param>
    /// <response code="204">Reaction passed on.</response>
    /// <response code="404">This device is not watching with a group.</response>
    /// <response code="429">Too many reactions in a short time.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Reactions")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> SendWatchReaction([FromBody, Required] WatchTogetherReactionDto request)
    {
        var session = await RequestHelpers.GetSession(_sessionManager, _userManager, HttpContext).ConfigureAwait(false);
        return await _watchTogetherManager.SendReactionAsync(session, request.Reaction!.Value).ConfigureAwait(false) switch
        {
            WatchReactionResult.Sent => NoContent(),
            WatchReactionResult.TooMany => StatusCode(StatusCodes.Status429TooManyRequests),
            _ => NotFound()
        };
    }

    private ActionResult Refuse(WatchInvitationResult result) => result switch
    {
        WatchInvitationResult.TooManyTries => StatusCode(StatusCodes.Status429TooManyRequests),
        WatchInvitationResult.NoAccess or WatchInvitationResult.TooMany => Conflict(),
        _ => NotFound()
    };

    private ActionResult Answer(bool found) => found ? NoContent() : NotFound();
}
