using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.SyncPlay;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.SyncPlay;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

public class WatchChoiceTests : WatchGroupTestBase
{
    private const string Link = "https://www.youtube.com/watch?v=aqz-KE-bpKQ";

    [Fact]
    public async Task Suggest_CountsAsAVoteAndTellsTheOthersOnce()
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl);

        Assert.Equal(WatchSuggestionResult.Ok, await SuggestAsync(Anna, group, Charade));
        Assert.Equal(WatchSuggestionResult.Ok, await SuggestAsync(Ben, group, Metropolis));

        var suggestions = await GetAsync(Carl, group);
        Assert.Equal(["Charade", "Metropolis"], suggestions.Select(i => i.Pick.Name));
        Assert.Equal([Anna.Id], suggestions[0].VotedBy);
        Assert.All(suggestions, i => Assert.True(i.IsLeading && i.CanWin && !i.IsWinner));
        var draft = Assert.Single(Told);
        Assert.Equal((NotificationEvent.ChoiceStarted, NotificationTopics.Choice(group)), (draft.Event, draft.Topic));
        Assert.Equal("Charade", draft.Details.Title);
        Assert.Equal(3, Sent[0].People.Count);
    }

    [Fact]
    public async Task Suggest_SomethingThatIsThereAlready_IsAVote()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        await SuggestAsync(Ben, group, Charade);
        Clock.Now += TimeSpan.FromSeconds(1);
        await Manager.SuggestAsync(Anna.Id, group, new WatchPickRequest(null, Link, WatchLinkKind.YouTube, "Big Buck Bunny", null));
        await Manager.SuggestAsync(Ben.Id, group, new WatchPickRequest(null, Link, WatchLinkKind.YouTube, "Another name", null));

        var suggestions = await GetAsync(Ben, group);

        Assert.Equal(2, suggestions.Count);
        Assert.All(suggestions, i => Assert.Equal(2, i.VotedBy.Count));
        Assert.Equal(("Big Buck Bunny", Link), (suggestions[1].Pick.Name, suggestions[1].Pick.Link!.Url));
    }

    [Fact]
    public async Task Suggest_NoMoreThanAFewPerPerson()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        for (var i = 0; i < WatchTogetherManager.MaxSuggestions; i++)
        {
            Assert.Equal(WatchSuggestionResult.Ok, await Manager.SuggestAsync(Anna.Id, group, new WatchPickRequest(null, Link + i, WatchLinkKind.YouTube)));
        }

        Assert.Equal(WatchSuggestionResult.TooMany, await SuggestAsync(Anna, group, Charade));
        Assert.Equal(WatchSuggestionResult.Ok, await SuggestAsync(Ben, group, Charade));
        Assert.Equal(WatchSuggestionResult.Ok, await SuggestAsync(Anna, group, Charade));
    }

    [Fact]
    public async Task Suggest_WhatSomebodyMayNotSee_IsRefused()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        Hidden.Add((Ben.Id, Charade));

        Assert.Equal(WatchSuggestionResult.NotForEverybody, await SuggestAsync(Anna, group, Charade));
        Assert.Equal(WatchSuggestionResult.NotFound, await SuggestAsync(Ben, group, Charade));
        Assert.Equal(WatchSuggestionResult.NotFound, await SuggestAsync(Ben, group, Guid.NewGuid()));
        Assert.Empty(await GetAsync(Anna, group));
        Assert.Empty(Told);
    }

    [Fact]
    public async Task Outsider_GetsNothing()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        var id = (await GetAsync(Anna, group))[0].Id;
        await InviteAsync(Anna, group, Dora);

        foreach (var outsider in new[] { Carl, Dora })
        {
            Assert.Null(await Manager.GetSuggestionsAsync(outsider.Id, group));
            Assert.Equal(WatchSuggestionResult.NotFound, await SuggestAsync(outsider, group, Charade));
            Assert.False(await Manager.VoteAsync(outsider.Id, group, id, true));
            Assert.False(await Manager.RemoveSuggestionAsync(outsider.Id, group, id));
            Assert.Equal((false, null), await Manager.DecideAsync(outsider.Id, group, [id]));
            Assert.False(await Manager.FinishChoiceAsync(outsider.Id, group));
            Assert.Null(await Manager.GetWatchableAsync(outsider.Id, group, [Charade]));
        }

        Assert.Equal(1, (await Manager.GetGroupsAsync(Anna.Id)).Single().SuggestionCount);
        Assert.Equal(0, (await Manager.GetGroupsAsync(Dora.Id)).Single().SuggestionCount);
    }

    [Fact]
    public async Task Decide_TheMostVotesWin_AndEverybodyGetsTheSameAnswer()
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl);
        await SuggestAsync(Anna, group, Charade);
        await SuggestAsync(Ben, group, Metropolis);
        var metropolis = (await GetAsync(Anna, group))[1].Id;
        await Manager.VoteAsync(Carl.Id, group, metropolis, true);

        // On an old screen both still lead
        Assert.Equal((true, null), await Manager.DecideAsync(Anna.Id, group, (await GetAsync(Anna, group)).Select(i => i.Id).ToList()));

        var (_, winner) = await Manager.DecideAsync(Anna.Id, group, [metropolis]);
        Assert.Equal(Metropolis, winner!.ItemId);

        // Somebody who taps while it starts does not undo it
        await Manager.VoteAsync(Ben.Id, group, metropolis, false);
        await Manager.VoteAsync(Carl.Id, group, metropolis, false);
        Assert.Equal(Metropolis, (await Manager.DecideAsync(Ben.Id, group, [metropolis])).Winner!.ItemId);

        Assert.True(await Manager.FinishChoiceAsync(Anna.Id, group));
        Assert.Empty(await GetAsync(Anna, group));
        Assert.Contains(NotificationTopics.Choice(group), Withdrawn);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Finish_TellsTheOthersWhatComesNext(bool isNext)
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl);
        await SuggestAsync(Anna, group, Charade);
        await Manager.DecideAsync(Anna.Id, group, [(await GetAsync(Anna, group))[0].Id]);
        Sent.Clear();

        await Manager.FinishChoiceAsync(Anna.Id, group, isNext);
        await Manager.FinishChoiceAsync(Ben.Id, group, isNext);

        var news = Sent.Where(i => i.Update.NextTitle is not null).ToList();
        Assert.Equal(isNext ? 1 : 0, news.Count);
        Assert.All(news, i => Assert.Equal("Charade", i.Update.NextTitle));
        Assert.All(news, i => Assert.Equal(new HashSet<Guid> { Ben.Id, Carl.Id }, i.People.ToHashSet()));
    }

    [Fact]
    public async Task Watchable_LeavesOutWhatSomebodyMayNotSee()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await Manager.InviteAsync(Anna.Id, group, [Carl.Id]);
        Hidden.Add((Ben.Id, Charade));
        Hidden.Add((Carl.Id, Sintel));

        Assert.Equal([Metropolis], await Manager.GetWatchableAsync(Anna.Id, group, [Charade, Metropolis, Metropolis, Sintel, Guid.NewGuid()]));
        Assert.Null(await Manager.GetWatchableAsync(Dora.Id, group, [Metropolis]));
    }

    [Fact]
    public async Task Decide_ChanceBreaksATie()
    {
        var winners = new HashSet<Guid?>();
        var group = await MakeGroupAsync(Anna, Ben);
        for (var i = 0; i < 40; i++)
        {
            await SuggestAsync(Anna, group, Charade);
            await SuggestAsync(Ben, group, Metropolis);
            var both = (await GetAsync(Anna, group)).Select(suggestion => suggestion.Id).ToList();
            var (_, winner) = await Manager.DecideAsync(Anna.Id, group, both);
            winners.Add(winner!.ItemId);
            Assert.Single(await GetAsync(Ben, group), suggestion => suggestion.IsWinner);
            await Manager.FinishChoiceAsync(Anna.Id, group);
        }

        Assert.Equal(2, winners.Count);
    }

    [Fact]
    public async Task Decide_WithoutVotes_IsNoDecision()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        var id = (await GetAsync(Anna, group))[0].Id;
        await Manager.VoteAsync(Anna.Id, group, id, false);

        Assert.False((await GetAsync(Anna, group))[0].IsLeading);
        Assert.Equal((true, null), await Manager.DecideAsync(Anna.Id, group, [id]));
        Assert.Equal((true, null), await Manager.DecideAsync(Anna.Id, group, []));

        // What nobody decided stays
        await Manager.FinishChoiceAsync(Anna.Id, group);
        Assert.Single(await GetAsync(Anna, group));
    }

    [Fact]
    public async Task Vote_AfterADecision_OpensItAgain()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        var id = (await GetAsync(Anna, group))[0].Id;
        await Manager.DecideAsync(Anna.Id, group, [id]);
        Assert.True((await GetAsync(Ben, group))[0].IsWinner);

        Clock.Now += WatchTogetherManager.DecisionPeriod;
        await SuggestAsync(Ben, group, Metropolis);

        Assert.DoesNotContain(await GetAsync(Ben, group), i => i.IsWinner);
    }

    [Fact]
    public async Task Join_ATitleThatTheyMayNotSee_CantWinAndStaysASecret()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        await SuggestAsync(Ben, group, Charade);
        await SuggestAsync(Ben, group, Metropolis);
        Hidden.Add((Carl.Id, Charade));
        await InviteAsync(Anna, group, Carl);
        await Manager.ConnectAsync(Session(Carl), group);

        var seen = await GetAsync(Anna, group);
        Assert.Equal((false, false), (seen[0].CanWin, seen[0].IsLeading));
        Assert.True(seen[1].IsLeading);
        Assert.Equal("Metropolis", Assert.Single(await GetAsync(Carl, group)).Pick.Name);
        Assert.Equal(1, (await Manager.GetGroupsAsync(Carl.Id)).Single().SuggestionCount);
        Assert.False(await Manager.VoteAsync(Carl.Id, group, seen[0].Id, true));
        Assert.Equal(Metropolis, (await Manager.DecideAsync(Carl.Id, group, [seen[1].Id])).Winner!.ItemId);
    }

    [Fact]
    public async Task Leave_TakesTheVotesAlong()
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl);
        await SuggestAsync(Carl, group, Charade);
        await SuggestAsync(Carl, group, Metropolis);
        await SuggestAsync(Ben, group, Metropolis);

        await Manager.LeaveAsync(Carl.Id, group);

        var left = Assert.Single(await GetAsync(Anna, group));
        Assert.Equal("Metropolis", left.Pick.Name);
        Assert.Equal([Ben.Id], left.VotedBy);
    }

    [Fact]
    public async Task DeletedTitle_IsGoneForEverybody()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        await SuggestAsync(Ben, group, Charade);
        await SuggestAsync(Ben, group, Metropolis);

        DeleteFilm(Charade);

        var left = Assert.Single(await GetAsync(Anna, group));
        Assert.True(left.IsLeading);
        Assert.Equal(1, (await Manager.GetGroupsAsync(Anna.Id)).Single().SuggestionCount);
    }

    [Fact]
    public async Task Remove_OnlyOnesOwn()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        var id = (await GetAsync(Anna, group))[0].Id;

        Assert.False(await Manager.RemoveSuggestionAsync(Ben.Id, group, id));
        Assert.True(await Manager.RemoveSuggestionAsync(Anna.Id, group, id));
        Assert.Empty(await GetAsync(Anna, group));
        Assert.Contains(NotificationTopics.Choice(group), Withdrawn);
    }

    [Fact]
    public async Task Restart_KeepsTheVotes()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await SuggestAsync(Anna, group, Charade);
        await SuggestAsync(Ben, group, Charade);

        RestartManager();
        await Manager.StartAsync(CancellationToken.None);

        Assert.Equal(2, Assert.Single(await GetAsync(Ben, group)).VotedBy.Count);
    }

    private Task<WatchSuggestionResult> SuggestAsync(User user, Guid group, Guid film)
    {
        Clock.Now += TimeSpan.FromSeconds(1);
        return Manager.SuggestAsync(user.Id, group, new WatchPickRequest(film));
    }

    private async Task<IReadOnlyList<WatchSuggestionDto>> GetAsync(User user, Guid group)
        => await Manager.GetSuggestionsAsync(user.Id, group) ?? throw new InvalidOperationException("Not in the group");

    private Task InviteAsync(User user, Guid group, User friend) => Manager.InviteAsync(user.Id, group, [friend.Id]);
}
