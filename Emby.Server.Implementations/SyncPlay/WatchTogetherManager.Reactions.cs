using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.SyncPlay;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// Quick reactions while watching. They are passed on and forgotten.
/// </summary>
public partial class WatchTogetherManager
{
    /// <summary>
    /// How many reactions a person can send within <see cref="ReactionsPeriod"/>. The web client knows both numbers too.
    /// </summary>
    internal const int MaxReactions = 5;

    /// <summary>
    /// How long a reaction counts.
    /// </summary>
    internal static readonly TimeSpan ReactionsPeriod = TimeSpan.FromSeconds(4);

    private readonly RecentTries _reactions = new(MaxReactions, ReactionsPeriod);

    /// <inheritdoc />
    public async Task<WatchReactionResult> SendReactionAsync(SessionInfo session, WatchReaction reaction)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (_syncPlayManager.GetWatchGroupId(session.Id) is not { } groupId
            || _syncPlayManager.GetWatchGroup(groupId) is not { } live)
        {
            return WatchReactionResult.NotWatching;
        }

        if (!_reactions.TryAdd(session.UserId, Now))
        {
            return WatchReactionResult.TooMany;
        }

        await _sessionManager.SendMessageToUserSessions(
            live.ConnectedUsers.ToList(),
            SessionMessageType.WatchTogether,
            new WatchTogetherUpdate(groupId, Reaction: new WatchReactionDto(session.UserId, reaction)),
            CancellationToken.None).ConfigureAwait(false);
        return WatchReactionResult.Sent;
    }
}
