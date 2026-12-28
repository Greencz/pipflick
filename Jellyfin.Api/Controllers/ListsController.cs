using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Models.SocialDtos;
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

    /// <summary>
    /// Initializes a new instance of the <see cref="ListsController"/> class.
    /// </summary>
    /// <param name="lists">Instance of the <see cref="ISavedLists"/> interface.</param>
    public ListsController(ISavedLists lists)
    {
        _lists = lists;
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

    private ActionResult Answer(bool found) => found ? NoContent() : NotFound();
}
