using System;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Jellyfin.Api.Models.ConnectedAppsDtos;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// The setup of Radarr, Sonarr and Bazarr.
/// </summary>
[Authorize(Policy = Policies.RequiresElevation)]
public class ConnectedAppsController : BaseJellyfinApiController
{
    private readonly IConnectedApps _connectedApps;
    private readonly IConnectedAppsHealth _health;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectedAppsController"/> class.
    /// </summary>
    /// <param name="connectedApps">Instance of the <see cref="IConnectedApps"/> interface.</param>
    /// <param name="health">Instance of the <see cref="IConnectedAppsHealth"/> interface.</param>
    public ConnectedAppsController(IConnectedApps connectedApps, IConnectedAppsHealth health)
    {
        _connectedApps = connectedApps;
        _health = health;
    }

    /// <summary>
    /// Gets the connected apps, without their keys.
    /// </summary>
    /// <response code="200">Apps returned.</response>
    /// <returns>The apps.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<ConnectedAppsDto> GetConnectedApps()
    {
        var saved = _connectedApps.Options;
        var result = new ConnectedAppsDto { SetupStep = saved.SetupStep };
        foreach (var kind in Enum.GetValues<ConnectedAppKind>())
        {
            var from = saved.Get(kind);
            var to = result.Get(kind);
            to.Url = from.Url;
            to.HasApiKey = !string.IsNullOrEmpty(from.ApiKey);
            to.QualityProfileId = from.QualityProfileId;
            to.RootFolder = from.RootFolder;
            to.LanguageProfileId = from.LanguageProfileId;
        }

        return result;
    }

    /// <summary>
    /// Saves the connected apps.
    /// </summary>
    /// <param name="apps">The apps. A key that is left out stays as it was, but only for the same computer.</param>
    /// <response code="204">Apps saved.</response>
    /// <returns>Nothing.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult SaveConnectedApps([FromBody, Required] ConnectedAppsDto apps)
    {
        var saved = _connectedApps.Options;
        var options = new ConnectedAppsOptions { SetupStep = saved.SetupStep };
        foreach (var kind in Enum.GetValues<ConnectedAppKind>())
        {
            var from = apps.Get(kind);
            var to = options.Get(kind);
            to.Url = from.Url;
            if (!string.IsNullOrWhiteSpace(from.Url))
            {
                to.ApiKey = string.IsNullOrWhiteSpace(from.ApiKey) ? _connectedApps.GetSavedKey(kind, from.Url) : from.ApiKey;
            }

            to.QualityProfileId = from.QualityProfileId;
            to.RootFolder = from.RootFolder;
            to.LanguageProfileId = from.LanguageProfileId;
        }

        _connectedApps.Save(options);
        return NoContent();
    }

    /// <summary>
    /// Tries an app before it is saved.
    /// </summary>
    /// <param name="kind">The app.</param>
    /// <param name="app">Its address and key. Without a key the saved one is used, but only for the same computer.</param>
    /// <response code="200">App tried.</response>
    /// <returns>How it went.</returns>
    [HttpPost("{kind}/Check")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<ConnectedAppCheck>> CheckConnectedApp([FromRoute, Required] ConnectedAppKind kind, [FromBody, Required] ConnectedAppDto app)
    {
        var key = string.IsNullOrWhiteSpace(app.ApiKey) ? _connectedApps.GetSavedKey(kind, app.Url) : app.ApiKey;
        if (key.Length == 0 && !string.IsNullOrWhiteSpace(app.Url) && _connectedApps.IsSet(kind))
        {
            return new ConnectedAppCheck(ConnectedAppState.KeyNeeded);
        }

        return await _connectedApps.CheckAsync(kind, app.Url, key, HttpContext.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// Looks whether a saved app answers, is set up and sees the same files. Nothing is changed or downloaded.
    /// </summary>
    /// <param name="kind">The app.</param>
    /// <response code="200">App looked at.</response>
    /// <returns>What works and what does not.</returns>
    [HttpGet("{kind}/Health")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<ConnectedAppHealth>> GetConnectedAppHealth([FromRoute, Required] ConnectedAppKind kind)
        => await _health.LookAsync(kind, HttpContext.RequestAborted).ConfigureAwait(false);

    /// <summary>
    /// Remembers where the guided setup was left.
    /// </summary>
    /// <param name="step">The screen.</param>
    /// <response code="204">Screen remembered.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("SetupStep")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult SetSetupStep([FromQuery, Required] ConnectedAppsSetupStep step)
    {
        var saved = _connectedApps.Options;
        var options = new ConnectedAppsOptions { Radarr = saved.Radarr, Sonarr = saved.Sonarr, Bazarr = saved.Bazarr, SetupStep = step };
        _connectedApps.Save(options);
        return NoContent();
    }
}
