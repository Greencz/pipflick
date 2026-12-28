using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Requests;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.Social;

namespace Jellyfin.Server.Implementations.Events.Consumers.Library;

/// <summary>
/// Tells people who have the app open what became of the films and series they asked for.
/// </summary>
public class MediaRequestNewsNotifier : IEventConsumer<MediaRequestNewsEventArgs>
{
    private readonly ISessionManager _sessionManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaRequestNewsNotifier"/> class.
    /// </summary>
    /// <param name="sessionManager">The session manager.</param>
    public MediaRequestNewsNotifier(ISessionManager sessionManager)
    {
        _sessionManager = sessionManager;
    }

    /// <inheritdoc />
    public Task OnEvent(MediaRequestNewsEventArgs eventArgs)
        => _sessionManager.SendMessageToUserSessions(
            eventArgs.UserIds.ToList(),
            SessionMessageType.Social,
            new SocialUpdate(
                SocialPart.Requests,
                eventArgs.AskedBy,
                eventArgs.Title,
                eventArgs.News,
                eventArgs.Reason,
                eventArgs.Problem,
                eventArgs.EpisodesHere,
                eventArgs.EpisodesWanted),
            CancellationToken.None);
}
