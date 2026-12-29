using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.ConnectedApps;

namespace MediaBrowser.Controller.ConnectedApps;

/// <summary>
/// Finds out whether the connected apps can do their work, and what is in the way.
/// </summary>
public interface IConnectedAppsHealth
{
    /// <summary>
    /// Looks at a saved app. Nothing is changed or downloaded.
    /// </summary>
    /// <param name="kind">The app.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What works and what does not.</returns>
    Task<ConnectedAppHealth> LookAsync(ConnectedAppKind kind, CancellationToken cancellationToken);
}
