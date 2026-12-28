using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Requests;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// Keeps how requests are treated in its own configuration file.
/// </summary>
public class MediaRequestsConfigurationFactory : IConfigurationFactory
{
    /// <inheritdoc />
    public IEnumerable<ConfigurationStore> GetConfigurations()
        =>
        [
            new ConfigurationStore
            {
                Key = MediaRequestsOptions.ConfigurationKey,
                ConfigurationType = typeof(MediaRequestsOptions)
            }
        ];
}
