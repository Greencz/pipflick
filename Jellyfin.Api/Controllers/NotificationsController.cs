using System;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Models.NotificationDtos;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Model.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// What you should hear about. Everybody only gets to their own.
/// </summary>
[Authorize]
public class NotificationsController : BaseJellyfinApiController
{
    private readonly INotifications _notifications;
    private readonly IPushDevices _devices;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationsController"/> class.
    /// </summary>
    /// <param name="notifications">Instance of the <see cref="INotifications"/> interface.</param>
    /// <param name="devices">Instance of the <see cref="IPushDevices"/> interface.</param>
    public NotificationsController(INotifications notifications, IPushDevices devices)
    {
        _notifications = notifications;
        _devices = devices;
    }

    /// <summary>
    /// Gets your notifications.
    /// </summary>
    /// <param name="beforeId">Only older ones than this.</param>
    /// <param name="limit">How many at most.</param>
    /// <response code="200">Notifications returned.</response>
    /// <returns>The notifications, the latest first.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<NotificationsDto>> GetNotifications([FromQuery] long? beforeId, [FromQuery] int limit = 30)
        => await _notifications.GetAsync(User.GetUserId(), beforeId, limit).ConfigureAwait(false);

    /// <summary>
    /// Gets one of your notifications.
    /// </summary>
    /// <param name="notificationId">The id of the notification.</param>
    /// <response code="200">Notification returned.</response>
    /// <response code="404">You have no such notification.</response>
    /// <returns>The notification.</returns>
    [HttpGet("{notificationId:long}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<NotificationDto>> GetNotification([FromRoute, Required] long notificationId)
        => await _notifications.GetOneAsync(User.GetUserId(), notificationId).ConfigureAwait(false) is { } found ? found : NotFound();

    /// <summary>
    /// Marks your notifications as read.
    /// </summary>
    /// <param name="request">Which ones, or nothing for all of them.</param>
    /// <response code="204">Marked.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> MarkNotificationsRead([FromBody, Required] NotificationIdsDto request)
    {
        await _notifications.MarkReadAsync(User.GetUserId(), request.Ids).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>
    /// Says that this app just showed notifications, so that they are not sent to your devices as well.
    /// </summary>
    /// <param name="request">Which ones.</param>
    /// <response code="204">Noted.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Shown")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult MarkNotificationsShown([FromBody, Required] NotificationIdsDto request)
    {
        _notifications.MarkShown(User.GetUserId(), request.Ids ?? []);
        return NoContent();
    }

    /// <summary>
    /// Gets what you want to hear about.
    /// </summary>
    /// <response code="200">Settings returned.</response>
    /// <returns>The settings.</returns>
    [HttpGet("Settings")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<NotificationSettingsDto>> GetNotificationSettings()
        => await _notifications.GetSettingsAsync(User.GetUserId()).ConfigureAwait(false);

    /// <summary>
    /// Saves what you want to hear about.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <response code="204">Saved.</response>
    /// <response code="404">Nobody is signed in, only an app.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Settings")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> SaveNotificationSettings([FromBody, Required] NotificationSettingsDto settings)
    {
        if (User.GetUserId().Equals(Guid.Empty))
        {
            return NotFound();
        }

        await _notifications.SaveSettingsAsync(User.GetUserId(), settings).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>
    /// Gets your devices that show messages while the app is closed.
    /// </summary>
    /// <response code="200">Devices returned.</response>
    /// <returns>The devices, and what a browser needs to become one.</returns>
    [HttpGet("Devices")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<PushDevicesDto>> GetPushDevices()
        => await _devices.GetAsync(User.GetUserId(), User.GetDeviceId()).ConfigureAwait(false);

    /// <summary>
    /// Has this device show messages while the app is closed.
    /// </summary>
    /// <param name="request">What the browser says.</param>
    /// <response code="204">It does from now on.</response>
    /// <response code="400">The address does not belong to a push service this server knows.</response>
    /// <response code="404">Somebody removed the device.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Devices")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RegisterPushDevice([FromBody, Required] RegisterPushDeviceDto request)
    {
        if (User.GetUserId().Equals(Guid.Empty) || User.GetDeviceId() is not { Length: > 0 } deviceId)
        {
            return NotFound();
        }

        var registration = new PushRegistration(deviceId, User.GetDevice() ?? deviceId, request.Endpoint, request.PublicKey, request.Secret, request.TimeZone, request.OnlyIfKnown);
        return await _devices.RegisterAsync(User.GetUserId(), registration).ConfigureAwait(false) switch
        {
            PushRegistrationResult.Saved => NoContent(),
            PushRegistrationResult.Unknown => NotFound(),
            _ => BadRequest()
        };
    }

    /// <summary>
    /// Removes one of your devices.
    /// </summary>
    /// <param name="id">The id of the device.</param>
    /// <response code="204">Removed.</response>
    /// <response code="404">You have no such device.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("Devices/{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemovePushDevice([FromRoute, Required] Guid id)
        => await _devices.RemoveAsync(User.GetUserId(), id).ConfigureAwait(false) ? NoContent() : NotFound();

    /// <summary>
    /// Sends a message to one of your devices to try it out.
    /// </summary>
    /// <param name="id">The id of the device.</param>
    /// <response code="204">The push service passes it on.</response>
    /// <response code="404">You have no such device.</response>
    /// <response code="502">The push service did not take it.</response>
    /// <returns>Nothing.</returns>
    [HttpPost("Devices/{id}/Test")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult> TestPushDevice([FromRoute, Required] Guid id)
        => await _devices.TestAsync(User.GetUserId(), id, HttpContext.RequestAborted).ConfigureAwait(false) switch
        {
            true => NoContent(),
            false => StatusCode(StatusCodes.Status502BadGateway),
            null => NotFound()
        };
}
