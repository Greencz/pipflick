using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using MediaBrowser.Controller.Statistics;
using MediaBrowser.Model.Statistics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// How much you and your friends watched.
/// </summary>
[Authorize]
public class StatisticsController : BaseJellyfinApiController
{
    private readonly IWatchStatistics _statistics;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatisticsController"/> class.
    /// </summary>
    /// <param name="statistics">The statistics.</param>
    public StatisticsController(IWatchStatistics statistics)
    {
        _statistics = statistics;
    }

    /// <summary>
    /// Gets how much you and your friends watched.
    /// </summary>
    /// <param name="period">How far back to count.</param>
    /// <param name="utcOffsetMinutes">Your time zone in minutes from UTC.</param>
    /// <response code="200">Statistics returned.</response>
    /// <returns>The statistics.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<StatisticsDto>> GetStatistics([FromQuery] StatisticsPeriod period, [FromQuery, Range(-840, 840)] int utcOffsetMinutes)
        => await _statistics.GetAsync(User.GetUserId(), period, TimeSpan.FromMinutes(utcOffsetMinutes)).ConfigureAwait(false);

    /// <summary>
    /// Gets the films and series you keep from your friends.
    /// </summary>
    /// <response code="200">Ids returned.</response>
    /// <returns>The ids of the films and series.</returns>
    [HttpGet("Hidden")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<Guid>>> GetHiddenTitles()
        => Ok(await _statistics.GetHiddenAsync(User.GetUserId()).ConfigureAwait(false));

    /// <summary>
    /// Keeps a film or series from your friends.
    /// </summary>
    /// <param name="itemId">The film or series.</param>
    /// <response code="204">Hidden.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Hidden/{itemId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> HideTitle([FromRoute, Required] Guid itemId)
    {
        await _statistics.SetHiddenAsync(User.GetUserId(), itemId, true).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>
    /// Shows a film or series to your friends again.
    /// </summary>
    /// <param name="itemId">The film or series.</param>
    /// <response code="204">Shown.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("Hidden/{itemId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> ShowTitle([FromRoute, Required] Guid itemId)
    {
        await _statistics.SetHiddenAsync(User.GetUserId(), itemId, false).ConfigureAwait(false);
        return NoContent();
    }
}
