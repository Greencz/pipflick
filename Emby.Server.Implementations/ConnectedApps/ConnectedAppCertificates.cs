using System.Net.Security;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Checks certificates as usual, but says so when that is what went wrong. Otherwise it looks like any other broken connection.
/// </summary>
public static class ConnectedAppCertificates
{
    /// <summary>
    /// Gets the options for the connections to the apps.
    /// </summary>
    public static SslClientAuthenticationOptions Options => new()
    {
        RemoteCertificateValidationCallback = (_, _, _, errors) => errors == SslPolicyErrors.None
            ? true
            : throw new ConnectedAppException(ConnectedAppState.BadCertificate, "The certificate is not valid")
    };
}
