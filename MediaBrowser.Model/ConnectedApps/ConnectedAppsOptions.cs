using System;

namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// The apps this server uses to get films, series and subtitles.
/// </summary>
public class ConnectedAppsOptions
{
    /// <summary>
    /// The name of this configuration. It holds keys, so it is not served as a named configuration.
    /// </summary>
    public const string ConfigurationKey = "connectedapps";

    /// <summary>
    /// Gets or sets the app for films.
    /// </summary>
    public ConnectedAppOptions Radarr { get; set; } = new();

    /// <summary>
    /// Gets or sets the app for series.
    /// </summary>
    public ConnectedAppOptions Sonarr { get; set; } = new();

    /// <summary>
    /// Gets or sets the app for subtitles.
    /// </summary>
    public ConnectedAppOptions Bazarr { get; set; } = new();

    /// <summary>
    /// Gets or sets where somebody left the guided setup, so that it goes on there on every device.
    /// </summary>
    public ConnectedAppsSetupStep SetupStep { get; set; }

    /// <summary>
    /// Gets the options of one app.
    /// </summary>
    /// <param name="kind">The app.</param>
    /// <returns>Its options.</returns>
    public ConnectedAppOptions Get(ConnectedAppKind kind) => kind switch
    {
        ConnectedAppKind.Radarr => Radarr,
        ConnectedAppKind.Sonarr => Sonarr,
        ConnectedAppKind.Bazarr => Bazarr,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
