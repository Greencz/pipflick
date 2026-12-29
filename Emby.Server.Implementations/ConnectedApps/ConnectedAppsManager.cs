using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Talks to Radarr, Sonarr and Bazarr.
/// </summary>
public class ConnectedAppsManager : IConnectedApps
{
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// People look up the key in the settings and copy the address from there.
    /// </summary>
    private static readonly string[] _pagesOfTheApps = ["settings", "system", "login", "calendar", "activity", "wanted", "history", "add"];

    private readonly IConfigurationManager _configurationManager;
    private readonly ConnectedAppClient _client;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectedAppsManager"/> class.
    /// </summary>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <param name="httpClientFactory">The http client factory.</param>
    public ConnectedAppsManager(IConfigurationManager configurationManager, IHttpClientFactory httpClientFactory)
        : this(configurationManager, new ConnectedAppClient(httpClientFactory))
    {
    }

    internal ConnectedAppsManager(IConfigurationManager configurationManager, ConnectedAppClient client)
    {
        _configurationManager = configurationManager;
        _client = client;
    }

    /// <inheritdoc />
    public ConnectedAppsOptions Options => (ConnectedAppsOptions)_configurationManager.GetConfiguration(ConnectedAppsOptions.ConfigurationKey);

    /// <summary>
    /// Makes an address out of what people type or copy from the browser.
    /// </summary>
    /// <param name="url">What was typed.</param>
    /// <returns>The address without a slash at the end, empty when it is not an address.</returns>
    public static string NormalizeUrl(string? url)
    {
        url = url?.Trim() ?? string.Empty;
        if (url.Length > 0 && !url.Contains("://", StringComparison.Ordinal))
        {
            url = "http://" + url;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !(uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) || uri.Host.Length == 0)
        {
            return string.Empty;
        }

        // Without a name and password, which would be saved and shown like the rest of the address
        var folders = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).TakeWhile(i => !_pagesOfTheApps.Contains(i, StringComparer.OrdinalIgnoreCase));
        return string.Join('/', folders.Prepend(uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)));
    }

    /// <inheritdoc />
    public bool IsSet(ConnectedAppKind kind)
    {
        var app = Options.Get(kind);
        return !string.IsNullOrEmpty(app.Url) && !string.IsNullOrEmpty(app.ApiKey);
    }

    /// <inheritdoc />
    public void Save(ConnectedAppsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        foreach (var kind in Enum.GetValues<ConnectedAppKind>())
        {
            var app = options.Get(kind);
            app.Url = NormalizeUrl(app.Url);
            app.ApiKey = app.ApiKey.Trim();
        }

        _configurationManager.SaveConfiguration(ConnectedAppsOptions.ConfigurationKey, options);
    }

    /// <inheritdoc />
    public string GetSavedKey(ConnectedAppKind kind, string url)
    {
        var saved = Options.Get(kind);
        return Uri.TryCreate(NormalizeUrl(url), UriKind.Absolute, out var wanted)
            && Uri.TryCreate(saved.Url, UriKind.Absolute, out var known)
            && string.Equals(wanted.Host, known.Host, StringComparison.OrdinalIgnoreCase)
                ? saved.ApiKey
                : string.Empty;
    }

    /// <inheritdoc />
    public async Task<ConnectedAppCheck> CheckAsync(ConnectedAppKind kind, string url, string apiKey, CancellationToken cancellationToken)
    {
        var address = NormalizeUrl(url);
        if (address.Length == 0)
        {
            return new ConnectedAppCheck(string.IsNullOrWhiteSpace(url) ? ConnectedAppState.NotSet : ConnectedAppState.NoAddress);
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ConnectedAppCheck(ConnectedAppState.NotSet);
        }

        var check = await new ConnectedAppProbe(_client).RunAsync(kind, address, apiKey.Trim(), cancellationToken).ConfigureAwait(false);
        return kind == ConnectedAppKind.Bazarr && check.Problems.Count > 0
            ? check with { Problems = check.Problems.Where(i => IsMissed(i)).ToList() }
            : check;

        // Who has no series does not need Bazarr to know Sonarr
        bool IsMissed(ConnectedAppProblem problem) => problem switch
        {
            ConnectedAppProblem.BazarrWithoutRadarr => IsSet(ConnectedAppKind.Radarr),
            ConnectedAppProblem.BazarrWithoutSonarr => IsSet(ConnectedAppKind.Sonarr),
            _ => true
        };
    }

    /// <inheritdoc />
    public async Task<T?> SendAsync<T>(ConnectedAppKind kind, HttpMethod method, string path, object? body = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        if (!IsSet(kind))
        {
            throw new ConnectedAppException(ConnectedAppState.NotSet, string.Format(CultureInfo.InvariantCulture, "{0} is not connected", kind));
        }

        var app = Options.Get(kind);
        var reply = await _client.SendAsync(method, app.Url, path, app.ApiKey, body, timeout ?? _defaultTimeout, ConnectedAppClient.LargeAnswer, cancellationToken).ConfigureAwait(false);
        if (reply.IsRefused)
        {
            throw new ConnectedAppException(ConnectedAppState.WrongKey, "The key was refused");
        }

        if (!reply.IsSuccess)
        {
            throw new ConnectedAppException(
                reply.Code == HttpStatusCode.NotFound ? ConnectedAppState.WrongApp : ConnectedAppState.Error,
                ReadError(reply.Text) ?? string.Format(CultureInfo.InvariantCulture, "{0} answered with {1}", kind, (int)reply.Code));
        }

        try
        {
            return string.IsNullOrWhiteSpace(reply.Text) ? default : JsonSerializer.Deserialize<T>(reply.Text, ConnectedAppClient.Json);
        }
        catch (JsonException ex)
        {
            throw new ConnectedAppException(ConnectedAppState.WrongApp, "The answer makes no sense", ex);
        }
    }

    /// <summary>
    /// Radarr and Sonarr send a list of problems or an object with a message, Bazarr plain text.
    /// </summary>
    private static string? ReadError(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                root = root[0];
            }

            if (root.ValueKind == JsonValueKind.Object)
            {
                return root.TryGetProperty("errorMessage", out var error) || root.TryGetProperty("message", out error) ? error.ToString() : null;
            }

            return root.ValueKind == JsonValueKind.String ? root.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
