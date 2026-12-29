using System;

namespace MediaBrowser.Model.ConnectedApps;

/// <summary>
/// What is remembered about the connected apps over a restart, so that nobody is told the same twice.
/// </summary>
public class ConnectedAppsWatchOptions
{
    /// <summary>
    /// The name of this configuration.
    /// </summary>
    public const string ConfigurationKey = "connectedappswatch";

    /// <summary>
    /// Gets or sets the apps that worked at their present address.
    /// </summary>
    public ConnectedAppKind[] Worked { get; set; } = Array.Empty<ConnectedAppKind>();

    /// <summary>
    /// Gets or sets the apps administrators were told about.
    /// </summary>
    public ConnectedAppKind[] Told { get; set; } = Array.Empty<ConnectedAppKind>();
}
