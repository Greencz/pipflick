using System;
using System.Linq;
using System.Threading.Tasks;
using Emby.Server.Implementations.SyncPlay;
using MediaBrowser.Model.SyncPlay;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

/// <summary>
/// How long somebody is asked to join by itself.
/// </summary>
public sealed class WatchNewInvitationTests : WatchGroupTestBase
{
    private async Task<WatchGroupDto> GetInvitationAsync()
        => (await Manager.GetGroupsAsync(Carl.Id)).Single();

    [Fact]
    public async Task Invitation_IsNewForAWhileAndStaysAfterwards()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await Manager.InviteAsync(Anna.Id, group, [Carl.Id]);
        Assert.True((await GetInvitationAsync()).IsNewInvitation);

        Clock.Now += WatchTogetherManager.NewInvitationPeriod - TimeSpan.FromSeconds(1);
        Assert.True((await GetInvitationAsync()).IsNewInvitation);

        Clock.Now += TimeSpan.FromSeconds(1);
        var old = await GetInvitationAsync();
        Assert.Equal((false, false, "anna"), (old.IsNewInvitation, old.IsJoined, old.InvitedBy));
        Assert.True(await Manager.ConnectAsync(Session(Carl), group));
    }

    [Fact]
    public async Task Invitation_MadeOnceMore_IsNewAgain()
    {
        await Manager.CreateGroupAsync(Anna.Id, [Carl.Id]);
        Clock.Now += TimeSpan.FromHours(10);
        Assert.False((await GetInvitationAsync()).IsNewInvitation);

        await Manager.CreateGroupAsync(Anna.Id, [Carl.Id]);
        Assert.True((await GetInvitationAsync()).IsNewInvitation);
    }

    [Fact]
    public async Task Invitation_IsOnlyNewForThoseWhoHaveNotJoined()
    {
        var group = await Manager.CreateGroupAsync(Anna.Id, [Carl.Id]);
        Assert.False(group.IsNewInvitation);

        await Manager.ConnectAsync(Session(Carl), group.Id);
        Assert.False((await GetInvitationAsync()).IsNewInvitation);
    }
}
