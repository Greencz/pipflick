using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.ConnectedApps;

namespace MediaBrowser.Controller.ConnectedApps;

/// <summary>
/// Talks to Radarr, Sonarr and Bazarr.
/// </summary>
public interface IConnectedApps
{
    /// <summary>
    /// Gets the saved options, keys included.
    /// </summary>
    ConnectedAppsOptions Options { get; }

    /// <summary>
    /// Whether an address and a key are saved for an app.
    /// </summary>
    /// <param name="kind">The app.</param>
    /// <returns>Whether it can be used.</returns>
    bool IsSet(ConnectedAppKind kind);

    /// <summary>
    /// Saves the options.
    /// </summary>
    /// <param name="options">The options.</param>
    void Save(ConnectedAppsOptions options);

    /// <summary>
    /// Tries an app without saving anything.
    /// </summary>
    /// <param name="kind">The app that should answer.</param>
    /// <param name="url">The address.</param>
    /// <param name="apiKey">The key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How it went, with the choices the app offers.</returns>
    Task<ConnectedAppCheck> CheckAsync(ConnectedAppKind kind, string url, string apiKey, CancellationToken cancellationToken);

    /// <summary>
    /// Asks a saved app for something.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="kind">The app.</param>
    /// <param name="method">The method.</param>
    /// <param name="path">The path and query, starting with a slash.</param>
    /// <param name="body">The body to send as JSON.</param>
    /// <param name="timeout">How long to wait, 20 seconds when not given.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The answer, null when it is empty.</returns>
    /// <exception cref="ConnectedAppException">The app is not set, does not answer or refuses.</exception>
    Task<T?> SendAsync<T>(ConnectedAppKind kind, HttpMethod method, string path, object? body = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}
