using System.Threading;
using System.Threading.Tasks;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// Sends messages to devices.
/// </summary>
public interface IPushSender
{
    /// <summary>
    /// Sends a message in the background, and tries again when it does not work.
    /// </summary>
    /// <param name="job">The message.</param>
    void Queue(PushJob job);

    /// <summary>
    /// Sends a message once and waits for the answer.
    /// </summary>
    /// <param name="job">The message.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What the push service said.</returns>
    Task<PushResult> SendAsync(PushJob job, CancellationToken cancellationToken);
}
