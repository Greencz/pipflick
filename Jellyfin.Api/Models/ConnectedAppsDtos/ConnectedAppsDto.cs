using System;
using MediaBrowser.Model.ConnectedApps;

namespace Jellyfin.Api.Models.ConnectedAppsDtos;

/// <summary>
/// The connected apps, as the settings page sees them.
/// </summary>
public class ConnectedAppsDto
{
    /// <summary>
    /// Gets or sets the app for films.
    /// </summary>
    public ConnectedAppDto Radarr { get; set; } = new();

    /// <summary>
    /// Gets or sets the app for series.
    /// </summary>
    public ConnectedAppDto Sonarr { get; set; } = new();

    /// <summary>
    /// Gets or sets the app for subtitles.
    /// </summary>
    public ConnectedAppDto Bazarr { get; set; } = new();

    /// <summary>
    /// Gets or sets where the guided setup was left. It is changed on its own, so it is ignored when apps are saved.
    /// </summary>
    public ConnectedAppsSetupStep SetupStep { get; set; }

    /// <summary>
    /// Gets one app.
    /// </summary>
    /// <param name="kind">Which one.</param>
    /// <returns>The app.</returns>
    internal ConnectedAppDto Get(ConnectedAppKind kind) => kind switch
    {
        ConnectedAppKind.Radarr => Radarr,
        ConnectedAppKind.Sonarr => Sonarr,
        ConnectedAppKind.Bazarr => Bazarr,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
