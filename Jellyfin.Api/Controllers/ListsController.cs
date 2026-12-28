using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Models.SocialDtos;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Controller.Social;
using MediaBrowser.Model.Social;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Lists of films and series, your own and those you have with friends.
/// </summary>
[Authorize]
public class ListsController : BaseJellyfinApiController
{
    private readonly ISavedLists _lists;
    private readonly IMediaRequests _requests;

    /// <summary>
    /// Initializes a new instance of the <see cref="ListsController"/> class.
    /// </summary>
    /// <param name="lists">Instance of the <see cref="ISavedLists"/> interface.</param>
    /// <param name="requests">Instance of the <see cref="IMediaRequests"/> interface.</param>
    public ListsController(ISavedLists lists, IMediaRequests requests)
    {
        _lists = lists;
        _requests = requests;
    }

    /// <summary>
    /// Gets the lists you see.
    /// </summary>
    /// <response code="200">Lists returned.</response>
    /// <returns>The lists.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SavedListDto>>> GetLists()
        => Ok(await _lists.GetAsync(User.GetUserId()).ConfigureAwait(false));

    /// <summary>
    /// Makes a list.
    /// </summary>
    /// <param name="request">How it should be.</param>
    /// <response code="200">List returned.</response>
    /// <returns>The list.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<SavedListDto>> CreateList([FromBody, Required] SaveListDto request)
        => await _lists.CreateAsync(User.GetUserId(), request.Name, request.UserIds).ConfigureAwait(false);

    /// <summary>
    /// Changes the name and the people of a list you made.
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <param name="request">How it should be.</param>
    /// <response code="204">Changed.</response>
    /// <response code="404">You have made no such list.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{listId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UpdateList([FromRoute, Required] Guid listId, [FromBody, Required] SaveListDto request)
        => Answer(await _lists.UpdateAsync(User.GetUserId(), listId, request.Name, request.UserIds).ConfigureAwait(false));

    /// <summary>
    /// Deletes a list you made for everybody, or leaves one somebody else made.
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <response code="204">Deleted or left.</response>
    /// <response code="404">You see no such list.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("{listId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteList([FromRoute, Required] Guid listId)
        => Answer(await _lists.DeleteAsync(User.GetUserId(), listId).ConfigureAwait(false));

    /// <summary>
    /// Saves a film or series to a list.
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <param name="itemId">The film or series.</param>
    /// <response code="204">Saved.</response>
    /// <response code="404">You see no such list or item.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{listId}/Items/{itemId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> AddToList([FromRoute, Required] Guid listId, [FromRoute, Required] Guid itemId)
        => Answer(await _lists.AddItemAsync(User.GetUserId(), listId, itemId).ConfigureAwait(false));

    /// <summary>
    /// Takes a film or series out of a list.
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <param name="itemId">The film or series.</param>
    /// <response code="204">Taken out.</response>
    /// <response code="404">You see no such list.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("{listId}/Items/{itemId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveFromList([FromRoute, Required] Guid listId, [FromRoute, Required] Guid itemId)
        => Answer(await _lists.RemoveItemAsync(User.GetUserId(), listId, itemId).ConfigureAwait(false));

    /// <summary>
    /// Saves a film or series to a list that is not here yet. It becomes the film or series itself once it turns up.
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">Its number at TMDB for a film or at TheTVDB for a series.</param>
    /// <response code="204">Saved.</response>
    /// <response code="404">You see no such list, or there is no such film or series.</response>
    /// <response code="502">Radarr or Sonarr did not answer.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{listId}/Wishes/{kind}/{externalId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult> AddWishToList([FromRoute, Required] Guid listId, [FromRoute, Required] MediaRequestKind kind, [FromRoute, Required] int externalId)
    {
        try
        {
            if (await _requests.FindAsync(kind, externalId, HttpContext.RequestAborted).ConfigureAwait(false) is not { } title)
            {
                return NotFound();
            }

            return Answer(title.ItemId is { } itemId
                ? await _lists.AddItemAsync(User.GetUserId(), listId, itemId).ConfigureAwait(false)
                : await _lists.AddWishAsync(User.GetUserId(), listId, title).ConfigureAwait(false));
        }
        catch (ConnectedAppException)
        {
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>
    /// Takes a film or series out of a list that is not here yet.
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">Its number at TMDB for a film or at TheTVDB for a series.</param>
    /// <response code="204">Taken out.</response>
    /// <response code="404">You see no such list.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("{listId}/Wishes/{kind}/{externalId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveWishFromList([FromRoute, Required] Guid listId, [FromRoute, Required] MediaRequestKind kind, [FromRoute, Required] int externalId)
        => Answer(await _lists.RemoveWishAsync(User.GetUserId(), listId, kind, externalId).ConfigureAwait(false));

    private ActionResult Answer(bool found) => found ? NoContent() : NotFound();
}
