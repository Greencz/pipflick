using System.Collections.Generic;

namespace MediaBrowser.Model.Notifications;

/// <summary>
/// The devices of a person.
/// </summary>
/// <param name="PublicKey">What a browser needs to accept messages from this server.</param>
/// <param name="Devices">The devices.</param>
public record PushDevicesDto(string PublicKey, IReadOnlyList<PushDeviceDto> Devices);
