using System.Net;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// What came back from an app.
/// </summary>
/// <param name="Code">The status.</param>
/// <param name="Text">The answer. It is never shown to anybody as it is.</param>
/// <param name="BaseUrl">The address the app really answers at.</param>
internal sealed record ConnectedAppReply(HttpStatusCode Code, string Text, string BaseUrl)
{
    public bool IsRefused => Code is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    public bool IsSuccess => (int)Code is >= 200 and < 300;
}
