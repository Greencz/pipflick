using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Constants;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Models.RequestDtos;
using Jellyfin.Database.Implementations.Enums;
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
    /// Gets films or series to look through that are not here.
    /// </summary>
    /// <param name="kind">Whether films or series are wanted.</param>
    /// <param name="list">Which of them.</param>
    /// <param name="genre">The number of a genre, or nothing for all of them.</param>
    /// <param name="page">Which page, starting with 1.</param>
    /// <param name="language">The language of titles and descriptions, like "cs".</param>
    /// <param name="yearFrom">The first year they may be from.</param>
    /// <param name="yearTo">The last year they may be from.</param>
    /// <param name="minutesFrom">How long a film or an episode is at least.</param>
    /// <param name="minutesTo">How long a film or an episode is at most.</param>
    /// <param name="rating">The rating they have at least.</param>
    /// <param name="originalLanguage">The language they were made in, like "cs".</param>
    /// <response code="200">Page returned.</response>
    /// <returns>One page.</returns>
    [HttpGet("Discover")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<MediaDiscoverDto>> DiscoverMedia(
        [FromQuery, Required] MediaRequestKind kind,
        [FromQuery] MediaDiscoverList list = MediaDiscoverList.Popular,
        [FromQuery] int? genre = null,
        [FromQuery, Range(1, 10)] int page = 1,
        [FromQuery, MaxLength(10)] string? language = null,
        [FromQuery, Range(1870, 2200)] int? yearFrom = null,
        [FromQuery, Range(1870, 2200)] int? yearTo = null,
        [FromQuery, Range(1, 1000)] int? minutesFrom = null,
        [FromQuery, Range(1, 1000)] int? minutesTo = null,
        [FromQuery, Range(1, 9)] int? rating = null,
        [FromQuery, RegularExpression("^[a-z]{2}$")] string? originalLanguage = null)
        => await _requests.DiscoverAsync(
            User.GetUserId(),
            kind,
            list,
            new MediaDiscoverFilter(genre, yearFrom, yearTo, minutesFrom, minutesTo, rating, originalLanguage),
            page,
            language,
            HttpContext.RequestAborted).ConfigureAwait(false);

    /// <summary>
    /// Gets what helps to decide whether to watch a film or series.
    /// </summary>
    /// <param name="kind">Whether it is a film or a series.</param>
    /// <param name="externalId">The number of a film at TMDB or of a series at TheTVDB.</param>
    /// <param name="language">The language of the genres, like "cs".</param>
    /// <response code="200">What is known.</response>
    /// <response code="404">Nothing is known.</response>
    /// <returns>Genres, rating, length, people and trailer.</returns>
    [HttpGet("About")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MediaAboutDto>> GetAbout(
        [FromQuery, Required] MediaRequestKind kind,
        [FromQuery, Required, Range(1, int.MaxValue)] int externalId,
        [FromQuery, MaxLength(10)] string? language = null)
        => await _requests.GetAboutAsync(kind, externalId, language, HttpContext.RequestAborted).ConfigureAwait(false) is { } about ? about : NotFound();

    /// <summary>
    /// Gets what a film is about that may not be here.
    /// </summary>
    /// <param name="externalId">The number of the film at TMDB.</param>
    /// <response code="200">Film returned.</response>
    /// <response code="404">There is no such film.</response>
    /// <response code="502">Radarr did not answer.</response>
    /// <returns>The film.</returns>
    [HttpGet("Movie/{externalId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<MediaTitleDto>> GetRequestableMovie([FromRoute, Required] int externalId)
    {
        try
        {
            // Whether it is in the library is not for everybody to know
            var title = await _requests.FindAsync(MediaRequestKind.Movie, externalId, HttpContext.RequestAborted).ConfigureAwait(false);
            return title is null ? NotFound() : title with { ItemId = null };
        }
        catch (ConnectedAppException ex)
        {
            return Explain(ex);
        }
    }

    /// <summary>
    /// Gets the seasons of a series and which of them are here.
    /// </summary>
    /// <param name="externalId">The number of the series at TheTVDB.</param>
    /// <response code="200">Seasons returned.</response>
    /// <response code="404">There is no such series.</response>
    /// <response code="502">Sonarr did not answer.</response>
    /// <returns>The seasons.</returns>
    [HttpGet("Series/{externalId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<SeriesSeasonsDto>> GetRequestableSeasons([FromRoute, Required] int externalId)
    {
        try
        {
            var seasons = await _requests.GetSeasonsAsync(User.GetUserId(), externalId, HttpContext.RequestAborted).ConfigureAwait(false);
            return seasons is null ? NotFound() : seasons;
        }
        catch (ConnectedAppException ex)
        {
            return Explain(ex);
        }
    }

    /// <summary>
    /// Asks for a film or series. It is downloaded at once, unless an administrator wants to be asked first.
    /// </summary>
    /// <param name="media">What is wanted.</param>
    /// <response code="200">Asked.</response>
    /// <response code="404">There is no such film or series.</response>
    /// <response code="502">Radarr or Sonarr did not do it.</response>
    /// <returns>What became of it.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<ActionResult<MediaAskResultDto>> AskForMedia([FromBody, Required] AskForMediaDto media)
        => AnswerAsync(() => _requests.AskAsync(
            User.GetUserId(),
            new MediaAsk(media.Kind, media.ExternalId, media.Seasons, media.WantsNewEpisodes, media.IsHidden, media.Quality, media.SubtitleLanguages),
            HttpContext.RequestAborted));

    /// <summary>
    /// Gets the qualities people can choose, how big they are and how quickly earlier downloads came.
    /// </summary>
    /// <param name="kind">Whether it is about films or series.</param>
    /// <param name="externalId">The number of a title, to get its present quality too.</param>
    /// <response code="200">Qualities returned.</response>
    /// <response code="502">Radarr or Sonarr did not answer.</response>
    /// <returns>The qualities.</returns>
    [HttpGet("Qualities")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<MediaQualitiesDto>> GetRequestQualities([FromQuery, Required] MediaRequestKind kind, [FromQuery, Range(1, int.MaxValue)] int? externalId = null)
    {
        try
        {
            return await _requests.GetQualitiesAsync(User.GetUserId(), kind, externalId, HttpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (ConnectedAppException ex)
        {
            return Explain(ex);
        }
    }

    /// <summary>
    /// Has a film or series come in another quality, also when it is here already.
    /// </summary>
    /// <param name="change">What to change.</param>
    /// <response code="200">The quality is changed, or it says why it has to wait.</response>
    /// <response code="404">You did not ask for it, or it can't be had in this quality.</response>
    /// <response code="502">Radarr or Sonarr did not answer.</response>
    /// <returns>What became of it.</returns>
    [HttpPost("Quality")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<ActionResult<MediaAskResultDto>> ChangeRequestQuality([FromBody, Required] ChangeQualityDto change)
        => AnswerAsync(() => _requests.ChangeQualityAsync(User.GetUserId(), change.Kind, change.ExternalId, change.Quality, HttpContext.RequestAborted));

    /// <summary>
    /// Says yes to a request.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <response code="200">Answered.</response>
    /// <response code="404">There is no such request.</response>
    /// <response code="502">Radarr or Sonarr did not do it.</response>
    /// <returns>What became of it.</returns>
    [HttpPost("{requestId}/Approve")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<ActionResult<MediaAskResultDto>> ApproveRequest([FromRoute, Required] Guid requestId)
        => AnswerAsync(() => _requests.ApproveAsync(requestId, HttpContext.RequestAborted));

    /// <summary>
    /// Says no to a request, and stops it when it was on its way.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="answer">Why.</param>
    /// <response code="204">Declined.</response>
    /// <response code="404">There is no such request that has not arrived yet.</response>
    /// <response code="409">Nothing was changed, because the files were here before or others want them.</response>
    /// <response code="502">Radarr or Sonarr did not stop it.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{requestId}/Decline")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult> DeclineRequest([FromRoute, Required] Guid requestId, [FromBody] DeclineRequestDto? answer)
    {
        try
        {
            return Answer(await _requests.DeclineAsync(User.GetUserId(), requestId, answer?.Reason, answer?.DeleteFiles == true, HttpContext.RequestAborted).ConfigureAwait(false));
        }
        catch (ConnectedAppException ex)
        {
            return Explain(ex);
        }
    }

    /// <summary>
    /// Shows a request of yours to your friends, or hides it from them.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="isHidden">Whether friends don't get to see it.</param>
    /// <response code="204">Changed.</response>
    /// <response code="404">You have no such request.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("{requestId}/Hidden")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> HideRequest([FromRoute, Required] Guid requestId, [FromQuery, Required] bool isHidden)
        => await _requests.SetHiddenAsync(User.GetUserId(), requestId, isHidden).ConfigureAwait(false) ? NoContent() : NotFound();

    /// <summary>
    /// Tries again after something went wrong.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <response code="200">Tried.</response>
    /// <response code="404">You have no such request.</response>
    /// <response code="502">Radarr or Sonarr did not do it.</response>
    /// <returns>What became of it.</returns>
    [HttpPost("{requestId}/Retry")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public Task<ActionResult<MediaAskResultDto>> RetryRequest([FromRoute, Required] Guid requestId)
        => AnswerAsync(() => _requests.RetryAsync(User.GetUserId(), requestId, HttpContext.RequestAborted));

    /// <summary>
    /// Cancels a request. The download stops when nobody else wants it, and what is in the library stays there.
    /// </summary>
    /// <param name="requestId">The id of the request.</param>
    /// <param name="deleteFiles">Whether the files that came because of it go too. Only administrators can do that.</param>
    /// <response code="204">Cancelled.</response>
    /// <response code="403">Only administrators can delete files.</response>
    /// <response code="404">You have no such request.</response>
    /// <response code="409">Nothing was changed, because the files were here before or others want them.</response>
    /// <response code="502">Radarr or Sonarr did not stop it.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("{requestId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult> RemoveRequest([FromRoute, Required] Guid requestId, [FromQuery] bool deleteFiles = false)
    {
        if (deleteFiles && !User.IsInRole(UserRoles.Administrator))
        {
            return Forbid();
        }

        try
        {
            return Answer(await _requests.RemoveAsync(User.GetUserId(), requestId, deleteFiles, HttpContext.RequestAborted).ConfigureAwait(false));
        }
        catch (ConnectedAppException ex)
        {
            return Explain(ex);
        }
    }

    /// <summary>
    /// Gets how requests are treated, and how much room there is.
    /// </summary>
    /// <response code="200">Settings returned.</response>
    /// <returns>The settings.</returns>
    [HttpGet("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<MediaRequestsSettingsDto>> GetRequestSettings()
        => await _requests.GetSettingsAsync(HttpContext.RequestAborted).ConfigureAwait(false);

    /// <summary>
    /// Changes how requests are treated.
    /// </summary>
    /// <param name="settings">How requests are treated.</param>
    /// <response code="204">Saved.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult SaveRequestSettings([FromBody, Required] SaveRequestSettingsDto settings)
    {
        _requests.SaveSettings(new MediaRequestsOptions { NeedsApproval = settings.NeedsApproval, KeepFreeGigabytes = settings.KeepFreeGigabytes, Qualities = settings.Qualities?.ToArray() ?? [MediaQuality.Hd, MediaQuality.FullHd], UsualQuality = settings.UsualQuality });
        return NoContent();
    }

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

    private async Task<ActionResult<MediaAskResultDto>> AnswerAsync(Func<Task<MediaAskOutcome>> action)
    {
        try
        {
            var outcome = await action().ConfigureAwait(false);
            return outcome == MediaAskOutcome.NotFound ? NotFound() : new MediaAskResultDto(outcome);
        }
        catch (ConnectedAppException ex)
        {
            return Explain(ex);
        }
    }

    private ActionResult Answer(MediaRemoveResult result) => result switch
    {
        MediaRemoveResult.Removed => NoContent(),
        MediaRemoveResult.FilesAreNotOurs => Conflict(),
        _ => NotFound()
    };

    // What the app itself said helps the administrator, others can't do anything with it
    private ObjectResult Explain(ConnectedAppException ex)
        => StatusCode(StatusCodes.Status502BadGateway, User.IsInRole(UserRoles.Administrator) ? ex.Message : string.Empty);
}
