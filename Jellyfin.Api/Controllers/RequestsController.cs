using System;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Jellyfin.Api.Constants;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Models.RequestDtos;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Model.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Asking for films and series that are not here yet.
/// </summary>
[Authorize]
public class RequestsController : BaseJellyfinApiController
{
    private readonly IMediaRequests _requests;

    /// <summary>
    /// Initializes a new instance of the <see cref="RequestsController"/> class.
    /// </summary>
    /// <param name="requests">What people asked for.</param>
    public RequestsController(IMediaRequests requests)
    {
        _requests = requests;
    }

    /// <summary>
    /// Gets what you asked for. Administrators get everybody's requests.
    /// </summary>
    /// <response code="200">Requests returned.</response>
    /// <returns>The requests.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<MediaRequestsDto>> GetRequests()
        => await _requests.GetAsync(User.GetUserId(), HttpContext.RequestAborted).ConfigureAwait(false);

    /// <summary>
    /// Looks for films and series that are not in the library.
    /// </summary>
    /// <param name="term">What to look for.</param>
    /// <response code="200">Films and series returned.</response>
    /// <returns>What could be asked for.</returns>
    [HttpGet("Search")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<MediaSearchDto>> SearchRequestable([FromQuery, Required, MaxLength(200)] string term)
        => await _requests.SearchAsync(User.GetUserId(), term, HttpContext.RequestAborted).ConfigureAwait(false);

    /// <summary>
    /// Asks for a film or series. An administrator's request is approved at once.
    /// </summary>
    /// <param name="media">What is wanted.</param>
    /// <response code="204">Asked.</response>
    /// <response code="404">There is no such film or series.</response>
    /// <response code="502">Radarr or Sonarr did not do it.</response>
    /// <returns>Nothing.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<ActionResult> AskForMedia([FromBody, Required] AskForMediaDto media)
        => AnswerAsync(() => _requests.AskAsync(User.GetUserId(), media.Kind, media.ExternalId, media.Seasons, HttpContext.RequestAborted));

    /// <summary>
    /// Says yes to a request.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <response code="204">It will be downloaded.</response>
    /// <response code="404">There is no such request.</response>
    /// <response code="502">Radarr or Sonarr did not do it.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{requestId}/Approve")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<ActionResult> ApproveRequest([FromRoute, Required] Guid requestId)
        => AnswerAsync(() => _requests.ApproveAsync(requestId, HttpContext.RequestAborted));

    /// <summary>
    /// Says no to a request.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <response code="204">Declined.</response>
    /// <response code="404">There is no such request that still waits.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{requestId}/Decline")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult> DeclineRequest([FromRoute, Required] Guid requestId)
        => AnswerAsync(() => _requests.DeclineAsync(requestId));

    /// <summary>
    /// Forgets a request.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <response code="204">Forgotten.</response>
    /// <response code="404">You have no such request.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("{requestId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult> RemoveRequest([FromRoute, Required] Guid requestId)
        => AnswerAsync(() => _requests.RemoveAsync(User.GetUserId(), requestId));

    /// <summary>
    /// Remembers that you looked at your requests.
    /// </summary>
    /// <response code="204">Remembered.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Seen")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> MarkRequestsSeen()
    {
        await _requests.MarkSeenAsync(User.GetUserId()).ConfigureAwait(false);
        return NoContent();
    }

    private async Task<ActionResult> AnswerAsync(Func<Task<bool>> action)
    {
        try
        {
            return await action().ConfigureAwait(false) ? NoContent() : NotFound();
        }
        catch (ConnectedAppException ex)
        {
            // What the app itself said helps the administrator, others can't do anything with it
            return StatusCode(StatusCodes.Status502BadGateway, User.IsInRole(UserRoles.Administrator) ? ex.Message : string.Empty);
        }
    }
}
