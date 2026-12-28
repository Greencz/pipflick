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

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectedAppsController"/> class.
    /// </summary>
    /// <param name="connectedApps">Instance of the <see cref="IConnectedApps"/> interface.</param>
    public ConnectedAppsController(IConnectedApps connectedApps)
    {
        _connectedApps = connectedApps;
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
        var result = new ConnectedAppsDto();
        foreach (var kind in Enum.GetValues<ConnectedAppKind>())
        {
            var from = saved.Get(kind);
            var to = result.Get(kind);
            to.Url = from.Url;
            to.HasApiKey = !string.IsNullOrEmpty(from.ApiKey);
            to.QualityProfileId = from.QualityProfileId;
            to.RootFolder = from.RootFolder;
        }

        return result;
    }

    /// <summary>
    /// Saves the connected apps.
    /// </summary>
    /// <param name="apps">The apps. A key that is left out stays as it was, without an address it is forgotten.</param>
    /// <response code="204">Apps saved.</response>
    /// <returns>Nothing.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult SaveConnectedApps([FromBody, Required] ConnectedAppsDto apps)
    {
        var saved = _connectedApps.Options;
        var options = new ConnectedAppsOptions();
        foreach (var kind in Enum.GetValues<ConnectedAppKind>())
        {
            var from = apps.Get(kind);
            var to = options.Get(kind);
            to.Url = from.Url;
            if (!string.IsNullOrWhiteSpace(from.Url))
            {
                to.ApiKey = string.IsNullOrWhiteSpace(from.ApiKey) ? saved.Get(kind).ApiKey : from.ApiKey;
            }

            to.QualityProfileId = from.QualityProfileId;
            to.RootFolder = from.RootFolder;
        }

        _connectedApps.Save(options);
        return NoContent();
    }

    /// <summary>
    /// Tries an app before it is saved.
    /// </summary>
    /// <param name="kind">The app.</param>
    /// <param name="app">Its address and key. Without a key the saved one is used.</param>
    /// <response code="200">App tried.</response>
    /// <returns>How it went.</returns>
    [HttpPost("{kind}/Check")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<ConnectedAppCheck>> CheckConnectedApp([FromRoute, Required] ConnectedAppKind kind, [FromBody, Required] ConnectedAppDto app)
        => await _connectedApps.CheckAsync(
            kind,
            app.Url,
            string.IsNullOrWhiteSpace(app.ApiKey) ? _connectedApps.Options.Get(kind).ApiKey : app.ApiKey,
            HttpContext.RequestAborted).ConfigureAwait(false);
}
