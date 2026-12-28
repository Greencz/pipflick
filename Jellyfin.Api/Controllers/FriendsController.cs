using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using MediaBrowser.Controller.Social;
using MediaBrowser.Model.Social;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Friends. One asks, the other says yes.
/// </summary>
[Authorize]
public class FriendsController : BaseJellyfinApiController
{
    private readonly IFriends _friends;

    /// <summary>
    /// Initializes a new instance of the <see cref="FriendsController"/> class.
    /// </summary>
    /// <param name="friends">Instance of the <see cref="IFriends"/> interface.</param>
    public FriendsController(IFriends friends)
    {
        _friends = friends;
    }

    /// <summary>
    /// Gets everybody else on this server and whether they are your friends.
    /// </summary>
    /// <response code="200">People returned.</response>
    /// <returns>The people.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<PersonDto>> GetFriends() => Ok(_friends.GetPeople(User.GetUserId()));

    /// <summary>
    /// Asks somebody to be your friend, or says yes when they asked you.
    /// </summary>
    /// <param name="userId">The other person.</param>
    /// <response code="204">Asked or accepted.</response>
    /// <response code="404">There is no such person.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{userId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> AddFriend([FromRoute, Required] Guid userId)
        => await _friends.AddAsync(User.GetUserId(), userId).ConfigureAwait(false) ? NoContent() : NotFound();

    /// <summary>
    /// Ends a friendship, says no, or takes back your question.
    /// </summary>
    /// <param name="userId">The other person.</param>
    /// <response code="204">Ended.</response>
    /// <response code="404">There was nothing to end.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("{userId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveFriend([FromRoute, Required] Guid userId)
        => await _friends.RemoveAsync(User.GetUserId(), userId).ConfigureAwait(false) ? NoContent() : NotFound();
}
