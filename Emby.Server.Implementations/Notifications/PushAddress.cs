using System;
using System.Linq;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// Tells the push services of the browsers from other addresses.
/// The address comes from a browser, and this server must never call one that somebody made up.
/// </summary>
internal static class PushAddress
{
    private const string Apple = "push.apple.com";

    /// <summary>
    /// Chrome and most others, Firefox, Safari, Edge.
    /// </summary>
    private static readonly string[] _services = ["fcm.googleapis.com", "push.services.mozilla.com", Apple, "notify.windows.com"];

    /// <summary>
    /// Whether this server may send to an address.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns><c>true</c> if it belongs to a known push service.</returns>
    internal static bool IsAllowed(string? address)
        => address is { Length: > 0 }
            && Uri.TryCreate(address, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && uri.UserInfo.Length == 0
            && uri.HostNameType == UriHostNameType.Dns
            && _services.Any(i => IsPartOf(uri, i));

    /// <summary>
    /// Whether it is an Apple device. Those are cut off when a message shows nothing.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns><c>true</c> if so.</returns>
    internal static bool IsApple(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && IsPartOf(uri, Apple);

    private static bool IsPartOf(Uri uri, string service)
        => uri.IdnHost.Equals(service, StringComparison.OrdinalIgnoreCase) || uri.IdnHost.EndsWith("." + service, StringComparison.OrdinalIgnoreCase);
}
