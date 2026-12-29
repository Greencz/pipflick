using System;
using System.Linq;
using System.Threading.Tasks;
using Emby.Server.Implementations.SyncPlay;
using MediaBrowser.Model.SyncPlay;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

public sealed class WatchReactionTests : WatchGroupTestBase
{
    [Fact]
    public async Task Reaction_ReachesOnlyThoseWhoAreWatching()
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl);
        Assert.Equal(WatchReactionResult.NotWatching, await Manager.SendReactionAsync(Session(Anna), WatchReaction.Laugh));

        await Manager.ConnectAsync(Session(Anna), group);
        await Manager.ConnectAsync(Session(Ben), group);
        Sent.Clear();
        Assert.Equal(WatchReactionResult.Sent, await Manager.SendReactionAsync(Session(Anna), WatchReaction.Scared));

        var (people, update) = Assert.Single(Sent);
        Assert.Equal(new[] { Anna.Id, Ben.Id }.Order(), people.Order());
        Assert.Equal(group, update.GroupId);
        Assert.Equal(new WatchReactionDto(Anna.Id, WatchReaction.Scared), update.Reaction);
        // Nobody who is away hears about it, and it is no message
        Assert.Empty(Told);
        Assert.Empty((await Manager.GetMessagesAsync(Anna.Id, group, null, 50))!);
    }

    [Fact]
    public async Task TooManyReactions_WaitForAWhile_OnlyForWhoeverSentThem()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await Manager.ConnectAsync(Session(Anna), group);
        await Manager.ConnectAsync(Session(Ben), group);
        for (var i = 0; i < WatchTogetherManager.MaxReactions; i++)
        {
            Assert.Equal(WatchReactionResult.Sent, await Manager.SendReactionAsync(Session(Anna), WatchReaction.Clap));
        }

        Sent.Clear();
        Assert.Equal(WatchReactionResult.TooMany, await Manager.SendReactionAsync(Session(Anna), WatchReaction.Clap));
        Assert.Empty(Sent);
        Assert.Equal(WatchReactionResult.Sent, await Manager.SendReactionAsync(Session(Ben), WatchReaction.Clap));

        Clock.Now += WatchTogetherManager.ReactionsPeriod;
        Assert.Equal(WatchReactionResult.Sent, await Manager.SendReactionAsync(Session(Anna), WatchReaction.Clap));
    }
}
