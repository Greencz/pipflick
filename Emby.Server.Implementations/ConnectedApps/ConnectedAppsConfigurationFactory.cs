using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.ConnectedApps;

namespace Emby.Server.Implementations.ConnectedApps;

/// <summary>
/// Keeps the connected apps in their own configuration file.
/// </summary>
public class ConnectedAppsConfigurationFactory : IConfigurationFactory
{
    /// <inheritdoc />
    public IEnumerable<ConfigurationStore> GetConfigurations()
        =>
        [
            new ConfigurationStore
            {
                Key = ConnectedAppsOptions.ConfigurationKey,
                ConfigurationType = typeof(ConnectedAppsOptions)
            },
            new ConfigurationStore
            {
                Key = ConnectedAppsWatchOptions.ConfigurationKey,
                ConfigurationType = typeof(ConnectedAppsWatchOptions)
            }
        ];
}
