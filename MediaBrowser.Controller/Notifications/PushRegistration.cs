namespace MediaBrowser.Controller.Notifications;

/// <summary>
/// What a browser says when it wants to show messages.
/// </summary>
/// <param name="DeviceId">The id the device signs in with.</param>
/// <param name="Name">How the device is called.</param>
/// <param name="Endpoint">The address at the push service.</param>
/// <param name="PublicKey">The public key of the device.</param>
/// <param name="Secret">The secret the messages are locked with.</param>
/// <param name="TimeZone">The time zone the device is in.</param>
/// <param name="OnlyIfKnown">Whether to leave it when somebody removed the device.</param>
public record PushRegistration(string DeviceId, string Name, string Endpoint, string PublicKey, string Secret, string? TimeZone, bool OnlyIfKnown);
