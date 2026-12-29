using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Sends requests to an address an administrator typed. It only follows to another place on the same computer,
/// reads only so much, waits only so long, and says in plain states what went wrong.
/// </summary>
internal sealed class ConnectedAppClient
{
    /// <summary>
    /// For an address nobody knows yet.
    /// </summary>
    public const int SmallAnswer = 4 * 1024 * 1024;

    /// <summary>
    /// A big library is a long list.
    /// </summary>
    public const int LargeAnswer = 128 * 1024 * 1024;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private const int MaxRedirects = 3;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly bool _isInContainer;

    public ConnectedAppClient(IHttpClientFactory httpClientFactory, bool? isInContainer = null)
    {
        _httpClientFactory = httpClientFactory;
        _isInContainer = isInContainer
            ?? (string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
                || File.Exists("/.dockerenv")
                || File.Exists("/run/.containerenv"));
    }

    /// <summary>
    /// Asks an app for something.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <param name="baseUrl">The address of the app, without a slash at the end.</param>
    /// <param name="path">The path and query, starting with a slash.</param>
    /// <param name="key">The key, or null to ask without one.</param>
    /// <param name="body">The body to send as JSON, or a <see cref="ConnectedAppForm"/>.</param>
    /// <param name="timeout">How long to wait.</param>
    /// <param name="maxBytes">How much to read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The answer, whatever its status.</returns>
    /// <exception cref="ConnectedAppException">There was no answer.</exception>
    public async Task<ConnectedAppReply> SendAsync(HttpMethod method, string baseUrl, string path, string? key, object? body, TimeSpan timeout, int maxBytes, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            // These are addresses in the home network, so without the client that races IPv4 and IPv6
            using var client = _httpClientFactory.CreateClient(NamedClient.ConnectedApps);
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.MaxResponseContentBufferSize = maxBytes;
            for (var redirects = 0; ; redirects++)
            {
                using var request = new HttpRequestMessage(method, baseUrl + path);
                if (!string.IsNullOrEmpty(key))
                {
                    request.Headers.TryAddWithoutValidation("X-Api-Key", key);
                }

                if (body is ConnectedAppForm form)
                {
                    request.Content = new FormUrlEncodedContent(form.Fields);
                }
                else if (body is not null)
                {
                    request.Content = JsonContent.Create(body, options: Json);
                }

                using var response = await client.SendAsync(request, limit.Token).ConfigureAwait(false);
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
                {
                    return new ConnectedAppReply(response.StatusCode, await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false), baseUrl);
                }

                baseUrl = redirects < MaxRedirects && Follow(request.RequestUri!, response.Headers.Location, path) is { } next
                    ? next
                    : throw new ConnectedAppException(ConnectedAppState.SentElsewhere, "It sends visitors somewhere else");
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ConnectedAppException(ConnectedAppState.TooSlow, "No answer in time", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ConnectedAppException(GetState(ex, baseUrl), "No answer", ex);
        }
    }

    /// <summary>
    /// Finds out where an app moved to. The key goes along, so only to the same computer, and never from https back to http.
    /// </summary>
    private static string? Follow(Uri from, Uri? location, string path)
    {
        if (location is null)
        {
            return null;
        }

        var to = location.IsAbsoluteUri ? location : new Uri(from, location);
        if (!string.Equals(to.Host, from.Host, StringComparison.OrdinalIgnoreCase)
            || !(to.Scheme == Uri.UriSchemeHttps || (to.Scheme == Uri.UriSchemeHttp && from.Scheme == Uri.UriSchemeHttp)))
        {
            return null;
        }

        // The same page somewhere else is fine, another page is one to sign in
        var page = new Uri(from.GetLeftPart(UriPartial.Authority) + path).PathAndQuery;
        return to.PathAndQuery.EndsWith(page, StringComparison.Ordinal)
            ? to.GetLeftPart(UriPartial.Authority) + to.PathAndQuery[..^page.Length].TrimEnd('/')
            : null;
    }

    private ConnectedAppState GetState(HttpRequestException exception, string url)
        => exception.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => ConnectedAppState.UnknownName,
            HttpRequestError.SecureConnectionError => (exception.GetBaseException() as ConnectedAppException)?.State ?? ConnectedAppState.NoHttps,
            HttpRequestError.ConfigurationLimitExceeded => ConnectedAppState.WrongApp,
            _ => _isInContainer && IsOwnComputer(url) ? ConnectedAppState.OwnContainer : ConnectedAppState.Unreachable
        };

    private static bool IsOwnComputer(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host is "0.0.0.0" or "[::]");
}
