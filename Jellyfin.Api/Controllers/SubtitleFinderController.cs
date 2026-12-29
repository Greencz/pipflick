using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Subtitles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Finding subtitles while watching. Everybody who can see a film can add subtitles to it.
/// </summary>
[Route("Videos/{itemId}/Subtitles")]
[Authorize]
public class SubtitleFinderController : BaseJellyfinApiController
{
    /// <summary>
    /// Shorter than the time after which a proxy between the browser and the server gives up.
    /// </summary>
    private static readonly TimeSpan _maxWait = TimeSpan.FromSeconds(20);

    private readonly ILibraryManager _libraryManager;
    private readonly ISubtitleFinder _subtitleFinder;
    private readonly ISubtitleTimings _subtitleTimings;
    private readonly ISubtitleFitChecker _fitChecker;
    private readonly ISubtitlePreparer _subtitlePreparer;

    /// <summary>
    /// Initializes a new instance of the <see cref="SubtitleFinderController"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="subtitleFinder">Instance of the <see cref="ISubtitleFinder"/> interface.</param>
    /// <param name="subtitleTimings">Instance of the <see cref="ISubtitleTimings"/> interface.</param>
    /// <param name="fitChecker">Instance of the <see cref="ISubtitleFitChecker"/> interface.</param>
    /// <param name="subtitlePreparer">Instance of the <see cref="ISubtitlePreparer"/> interface.</param>
    public SubtitleFinderController(
        ILibraryManager libraryManager,
        ISubtitleFinder subtitleFinder,
        ISubtitleTimings subtitleTimings,
        ISubtitleFitChecker fitChecker,
        ISubtitlePreparer subtitlePreparer)
    {
        _libraryManager = libraryManager;
        _subtitleFinder = subtitleFinder;
        _subtitleTimings = subtitleTimings;
        _fitChecker = fitChecker;
        _subtitlePreparer = subtitlePreparer;
    }

    /// <summary>
    /// Gets every language subtitles can be searched in.
    /// </summary>
    /// <param name="language">The language to name them in, or nothing for English.</param>
    /// <response code="200">Languages returned.</response>
    /// <returns>The languages, or why there are none.</returns>
    [HttpGet("/Subtitles/Languages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<SubtitleLanguagesDto>> GetSubtitleLanguages([FromQuery, StringLength(20)] string? language)
        => await _subtitleFinder.GetLanguagesAsync(language, HttpContext.RequestAborted).ConfigureAwait(false);

    /// <summary>
    /// Searches for subtitles. Ask again while the state says it is still searching.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="language">The only language to look for, or nothing for those Bazarr looks for anyway.</param>
    /// <param name="isFresh">Whether to search again when there is a recent result.</param>
    /// <response code="200">Results returned.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>The results.</returns>
    [HttpGet("Search")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SubtitleSearchDto>> SearchSubtitles(
        [FromRoute, Required] Guid itemId,
        [FromQuery] string? language = null,
        [FromQuery] bool isFresh = false)
        => GetVideo(itemId) is { } video
            ? await _subtitleFinder.SearchAsync(video, language, isFresh, _maxWait, HttpContext.RequestAborted).ConfigureAwait(false)
            : NotFound();

    /// <summary>
    /// Downloads subtitles that were found.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="subtitleId">The id of the result.</param>
    /// <response code="200">Download ended.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>How it ended and the new track.</returns>
    [HttpPost("Search/{subtitleId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SubtitleDownloadDto>> DownloadFoundSubtitles([FromRoute, Required] Guid itemId, [FromRoute, Required] string subtitleId)
        => GetVideo(itemId) is { } video
            ? await _subtitleFinder.DownloadAsync(video, subtitleId, HttpContext.RequestAborted).ConfigureAwait(false)
            : NotFound();

    /// <summary>
    /// Gets how far you moved the subtitles of a film.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <response code="200">Timings returned.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>The tracks that are moved.</returns>
    [HttpGet("Timings")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<SubtitleTimingDto>>> GetSubtitleTimings([FromRoute, Required] Guid itemId)
        => GetVideo(itemId) is { } video
            ? Ok(await _subtitleTimings.GetAsync(User.GetUserId(), video).ConfigureAwait(false))
            : NotFound();

    /// <summary>
    /// Remembers how far you moved a subtitle track.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="timing">The track and how far it is moved.</param>
    /// <response code="204">Timing saved.</response>
    /// <response code="404">Item or track not found.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Timings")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> SetSubtitleTiming([FromRoute, Required] Guid itemId, [FromBody, Required] SubtitleTimingDto timing)
        => GetVideo(itemId) is { } video && await _subtitleTimings.SetAsync(User.GetUserId(), video, timing).ConfigureAwait(false)
            ? NoContent()
            : NotFound();

    /// <summary>
    /// Gets which subtitles match the film. Ask again while one of them is still being checked.
    /// </summary>
    /// <param name="itemId">The film or episode.</param>
    /// <response code="200">Outcome returned.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>The tracks that can be checked.</returns>
    [HttpGet("Fits")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<SubtitleFitDto>> GetSubtitleFits([FromRoute, Required] Guid itemId)
    {
        if (GetVideo(itemId) is null)
        {
            return NotFound();
        }

        var fits = _fitChecker.GetFits(itemId);
        if (fits.Any(i => i.State == SubtitleFitState.Checking))
        {
            _subtitlePreparer.Queue(itemId);
        }

        return Ok(fits);
    }

    private Video? GetVideo(Guid itemId) => _libraryManager.GetItemById<Video>(itemId, User.GetUserId());
}
