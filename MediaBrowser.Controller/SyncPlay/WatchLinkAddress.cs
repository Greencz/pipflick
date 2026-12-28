using System;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;

namespace MediaBrowser.Controller.SyncPlay;

/// <summary>
/// The rules for an address somebody pastes. The server only keeps it, it never opens it.
/// </summary>
public static class WatchLinkAddress
{
    /// <summary>
    /// Tells whether an address may be watched together.
    /// </summary>
    /// <param name="url">The address.</param>
    /// <returns><c>true</c> for a plain web address without a user name or password.</returns>
    public static bool IsAllowed(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && url.Length <= WatchGroupLink.MaxUrlLength
            && !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\')
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            && uri.Host.Length > 0
            && uri.UserInfo.Length == 0
            && !GetAuthority(url).Contains('@', StringComparison.Ordinal);

    /// <summary>
    /// Gets the part between the slashes as it was written, because the parser hides an empty user name.
    /// </summary>
    private static string GetAuthority(string url) => url[(url.IndexOf(':', StringComparison.Ordinal) + 1)..].TrimStart('/').Split('/', '?', '#')[0];
}
