using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Notifications;

namespace MediaBrowser.Controller.Notifications;

/// <summary>
/// The browsers that show messages while the app is closed.
/// </summary>
public interface IPushDevices
{
    /// <summary>
    /// Gets the devices of a person.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="deviceId">The device that asks.</param>
    /// <returns>The devices, and the public key of this server.</returns>
    Task<PushDevicesDto> GetAsync(Guid userId, string? deviceId);

    /// <summary>
    /// Adds the device a person is using, or brings it up to date.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="registration">What the browser says.</param>
    /// <returns>What became of it.</returns>
    Task<PushRegistrationResult> RegisterAsync(Guid userId, PushRegistration registration);

    /// <summary>
    /// Removes a device of a person.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="id">The id of the device.</param>
    /// <returns><c>true</c> if this person had such a device.</returns>
    Task<bool> RemoveAsync(Guid userId, Guid id);

    /// <summary>
    /// Sends a message to a device to try it out, no matter what is switched off.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="id">The id of the device.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the push service took it, or null when this person has no such device.</returns>
    Task<bool?> TestAsync(Guid userId, Guid id, CancellationToken cancellationToken);
}
