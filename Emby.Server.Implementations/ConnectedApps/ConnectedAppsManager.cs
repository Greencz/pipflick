using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.ConnectedApps;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Talks to Radarr, Sonarr and Bazarr.
/// </summary>
public class ConnectedAppsManager : IConnectedApps
{
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromSeconds(20);

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IConfigurationManager _configurationManager;
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectedAppsManager"/> class.
    /// </summary>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <param name="httpClientFactory">The http client factory.</param>
    public ConnectedAppsManager(IConfigurationManager configurationManager, IHttpClientFactory httpClientFactory)
    {
        _configurationManager = configurationManager;
        _httpClientFactory = httpClientFactory;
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

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : string.Empty;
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
    public async Task<ConnectedAppCheck> CheckAsync(ConnectedAppKind kind, string url, string apiKey, CancellationToken cancellationToken)
    {
        var app = new ConnectedAppOptions { Url = NormalizeUrl(url), ApiKey = apiKey?.Trim() ?? string.Empty };
        if (app.Url.Length == 0 || app.ApiKey.Length == 0)
        {
            return new ConnectedAppCheck(ConnectedAppState.NotSet);
        }

        Task<JsonElement> Get(string path) => SendAsync<JsonElement>(app, HttpMethod.Get, path, null, TimeSpan.FromSeconds(10), cancellationToken);

        try
        {
            if (kind == ConnectedAppKind.Bazarr)
            {
                var status = await Get("/api/system/status").ConfigureAwait(false);
                return status.ValueKind == JsonValueKind.Object
                    && status.TryGetProperty("data", out var data)
                    && data.ValueKind == JsonValueKind.Object
                    && data.TryGetProperty("bazarr_version", out var bazarrVersion)
                    ? new ConnectedAppCheck(ConnectedAppState.Connected, bazarrVersion.ToString())
                    : new ConnectedAppCheck(ConnectedAppState.WrongApp);
            }

            var system = await Get("/api/v3/system/status").ConfigureAwait(false);
            if (system.ValueKind != JsonValueKind.Object
                || !system.TryGetProperty("appName", out var name)
                || !string.Equals(name.ToString(), kind.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return new ConnectedAppCheck(ConnectedAppState.WrongApp);
            }

            var profiles = await Get("/api/v3/qualityprofile").ConfigureAwait(false);
            var folders = await Get("/api/v3/rootfolder").ConfigureAwait(false);
            return new ConnectedAppCheck(
                ConnectedAppState.Connected,
                system.GetProperty("version").ToString(),
                profiles.EnumerateArray().Select(i => new ConnectedAppProfile(i.GetProperty("id").GetInt32(), i.GetProperty("name").ToString())).ToList(),
                folders.EnumerateArray().Select(i => i.GetProperty("path").ToString()).ToList());
        }
        catch (ConnectedAppException ex)
        {
            return new ConnectedAppCheck(ex.State);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new ConnectedAppCheck(ConnectedAppState.WrongApp);
        }
    }

    /// <inheritdoc />
    public Task<T?> SendAsync<T>(ConnectedAppKind kind, HttpMethod method, string path, object? body = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        => IsSet(kind)
            ? SendAsync<T>(Options.Get(kind), method, path, body, timeout ?? _defaultTimeout, cancellationToken)
            : throw new ConnectedAppException(ConnectedAppState.NotSet, string.Format(CultureInfo.InvariantCulture, "{0} is not connected", kind));

    private async Task<T?> SendAsync<T>(ConnectedAppOptions app, HttpMethod method, string path, object? body, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        using var request = new HttpRequestMessage(method, app.Url + path);
        request.Headers.TryAddWithoutValidation("X-Api-Key", app.ApiKey);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: _jsonOptions);
        }

        try
        {
            // These are addresses in the home network, so without the client that races IPv4 and IPv6
            var client = _httpClientFactory.CreateClient(NamedClient.DirectIp);
            client.Timeout = Timeout.InfiniteTimeSpan;
            using var response = await client.SendAsync(request, limit.Token).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new ConnectedAppException(ConnectedAppState.WrongKey, "The key was refused");
            }

            if (!response.IsSuccessStatusCode)
            {
                var state = response.StatusCode == HttpStatusCode.NotFound ? ConnectedAppState.WrongApp : ConnectedAppState.Error;
                throw new ConnectedAppException(state, ReadError(text) ?? response.ReasonPhrase ?? "Error");
            }

            return string.IsNullOrWhiteSpace(text) ? default : JsonSerializer.Deserialize<T>(text, _jsonOptions);
        }
        catch (JsonException ex)
        {
            throw new ConnectedAppException(ConnectedAppState.WrongApp, "The answer makes no sense", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ConnectedAppException(ConnectedAppState.Unreachable, "No answer", ex);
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
