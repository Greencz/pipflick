using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Emby.Server.Implementations.SyncPlay;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.SyncPlay;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

public class WatchPlanTests : WatchGroupTestBase
{
    private DateTime Tonight => Clock.Now.UtcDateTime.AddHours(8);

    [Fact]
    public async Task Plan_TellsTheOthersAndCountsMeIn()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await Manager.InviteAsync(Anna.Id, group, [Carl.Id]);
        Told.Clear();

        Assert.Equal(WatchPlanResult.Ok, await PlanAsync(Anna, group, Tonight, Charade));

        var plan = await GetPlanAsync(Ben);
        Assert.Equal(("Charade", false, Tonight, DateTimeKind.Utc), (plan!.Pick!.Name, plan.IsOpen, plan.StartsAt, plan.StartsAt.Kind));
        Assert.Equal([Anna.Id], plan.Coming);
        Assert.Empty(plan.NotComing);
        Assert.All([Ben, Carl], user => Assert.Equal((NotificationEvent.PlanMade, NotificationKind.Plan, "Charade", Tonight), Describe(LastTold(user))));
        Assert.Equal(Charade, LastTold(Ben).Details.PictureId);
        Assert.NotNull(await GetPlanAsync(Carl));
        Assert.Equal([(NotificationTopics.Group(group), Carl.Id)], Gone);
    }

    [Fact]
    public async Task Plan_IsPartOfWhatAnInvitationSays()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Tonight, Charade);
        var code = (await Manager.CreateInvitationAsync(Anna.Id, group)).Invitation!.Code;

        var plan = (await Manager.OpenInvitationAsync(Dora.Id, code)).Preview!.Group.Plan;
        Assert.Equal(("Charade", Tonight), (plan!.Pick!.Name, plan.StartsAt));
        Assert.Equal([Anna.Id], plan.Coming);

        // The title is not for somebody who may not see the film
        Hidden.Add((Dora.Id, Charade));
        Assert.Null((await Manager.OpenInvitationAsync(Dora.Id, code)).Preview!.Group.Plan!.Pick);
    }

    [Fact]
    public async Task Plan_OnlyInTheNearFutureAndForMembers()
    {
        var group = await MakeGroupAsync(Anna, Ben);

        Assert.Equal(WatchPlanResult.BadTime, await PlanAsync(Anna, group, Clock.Now.UtcDateTime, Charade));
        Assert.Equal(WatchPlanResult.BadTime, await PlanAsync(Anna, group, Tonight.AddYears(2), Charade));
        Assert.Equal(WatchPlanResult.NotFound, await PlanAsync(Dora, group, Tonight, Charade));
        Assert.Equal(WatchPlanResult.NotFound, await PlanAsync(Anna, group, Tonight, Guid.NewGuid()));
        Hidden.Add((Ben.Id, Charade));
        Assert.Equal(WatchPlanResult.NotForEverybody, await PlanAsync(Anna, group, Tonight, Charade));
        Assert.Null(await GetPlanAsync(Anna));
        Assert.False(await Manager.CancelPlanAsync(Anna.Id, group));
        Assert.False(await Manager.AnswerPlanAsync(Dora.Id, group, true));
        Assert.Empty(Told);
    }

    [Fact]
    public async Task Answer_ReachesWhoPlannedIt_AndJoinsTheGroup()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await Manager.InviteAsync(Anna.Id, group, [Carl.Id]);
        await PlanAsync(Anna, group, Tonight, Charade);
        Told.Clear();

        Assert.True(await Manager.AnswerPlanAsync(Carl.Id, group, true));
        Assert.True(await Manager.AnswerPlanAsync(Carl.Id, group, true));
        Assert.True(await Manager.AnswerPlanAsync(Ben.Id, group, false));

        Assert.Equal([NotificationEvent.PlanAccepted, NotificationEvent.PlanDeclined], Told.Select(i => i.Event));
        Assert.All(Told, i => Assert.Equal([Anna.Id], i.UserIds));
        var plan = await GetPlanAsync(Anna);
        Assert.Equal([Anna.Id, Carl.Id], plan!.Coming);
        Assert.Equal([Ben.Id], plan.NotComing);
        Assert.True((await Manager.GetGroupsAsync(Carl.Id)).Single().IsJoined);
    }

    [Fact]
    public async Task Answer_NoFromSomebodyInvited_DoesNotJoin()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await Manager.InviteAsync(Anna.Id, group, [Carl.Id]);
        await PlanAsync(Anna, group, Tonight, Charade);

        await Manager.AnswerPlanAsync(Carl.Id, group, false);

        Assert.False((await Manager.GetGroupsAsync(Carl.Id)).Single().IsJoined);
    }

    [Fact]
    public async Task Change_OfTheTimeAsksAgain_OfTheTitleDoesNot()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Tonight, Charade);
        await Manager.AnswerPlanAsync(Ben.Id, group, true);
        Told.Clear();

        await PlanAsync(Anna, group, Tonight, Charade);
        Assert.Empty(Told);

        await PlanAsync(Anna, group, Tonight, Metropolis);
        Assert.Equal((NotificationEvent.PlanChanged, NotificationKind.Plan, "Metropolis", Tonight), Describe(LastTold(Ben)));
        Assert.Equal(2, (await GetPlanAsync(Anna))!.Coming.Count);

        await PlanAsync(Ben, group, Tonight.AddDays(1), Metropolis);
        Assert.Equal((NotificationEvent.PlanChanged, NotificationKind.Plan, "Metropolis", Tonight.AddDays(1)), Describe(LastTold(Anna)));
        Assert.Contains(NotificationTopics.Plan(group), Withdrawn);
        Assert.Equal([Ben.Id], (await GetPlanAsync(Anna))!.Coming);
    }

    [Fact]
    public async Task Change_ShortlyBefore_ReachesWhoComesAtNightToo()
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl);
        await PlanAsync(Anna, group, Tonight, Charade);
        await Manager.AnswerPlanAsync(Ben.Id, group, true);
        Clock.Now += TimeSpan.FromHours(7);

        await PlanAsync(Anna, group, Tonight.AddHours(-6), Charade);

        Assert.True(LastTold(Ben).IsExpected);
        Assert.False(LastTold(Carl).IsExpected);
    }

    [Fact]
    public async Task Cancel_TellsWhoDidNotSayNo()
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl);
        await PlanAsync(Anna, group, Tonight, Charade);
        await Manager.AnswerPlanAsync(Carl.Id, group, false);
        Told.Clear();

        Assert.True(await Manager.CancelPlanAsync(Ben.Id, group));

        Assert.All(Told, i => Assert.Equal(NotificationEvent.PlanCancelled, i.Event));
        Assert.Equal([Anna.Id, Ben.Id], Told.SelectMany(i => i.UserIds).Order(GetOrder()));
        Assert.Null(await GetPlanAsync(Anna));
        Clock.Now += TimeSpan.FromHours(8);
        Told.Clear();
        await Manager.RemindAsync();
        Assert.Empty(Told);
    }

    [Fact]
    public async Task Reminder_ComesOnceForEverybodyWhoMayCome()
    {
        var group = await MakeGroupAsync(Anna, Ben, Carl, Dora);
        await PlanAsync(Anna, group, Tonight, Charade);
        await Manager.AnswerPlanAsync(Ben.Id, group, true);
        await Manager.AnswerPlanAsync(Carl.Id, group, false);
        Told.Clear();

        Clock.Now += TimeSpan.FromHours(8) - WatchTogetherManager.RemindBefore - TimeSpan.FromMinutes(1);
        Assert.Equal(TimeSpan.FromMinutes(1), await Manager.RemindAsync());
        Assert.Empty(Told);

        Clock.Now += TimeSpan.FromMinutes(1);
        await Manager.RemindAsync();
        await Manager.RemindAsync();

        Assert.Equal(3, Told.Count);
        Assert.All(Told, i => Assert.Equal(NotificationEvent.PlanSoon, i.Event));
        Assert.True(LastTold(Ben).IsExpected && LastTold(Anna).IsExpected);
        Assert.False(LastTold(Dora).IsExpected);
        Assert.DoesNotContain(Told, i => i.UserIds.Contains(Carl.Id));
    }

    [Fact]
    public async Task Reminder_SurvivesARestart_WithoutRepeating()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Tonight, Charade);
        Told.Clear();

        // Off at the moment it was due
        Clock.Now += TimeSpan.FromHours(8) - TimeSpan.FromMinutes(5);
        RestartManager();
        await Manager.RemindAsync(true);
        Assert.Equal(2, Told.Count);

        // Ben's was written down before the next restart, Anna's was not
        await using (var context = CreateDbContext())
        {
            context.UserNotifications.Add(new UserNotification
            {
                UserId = Ben.Id,
                Kind = NotificationKind.Plan,
                Event = NotificationEvent.PlanSoon,
                Topic = NotificationTopics.Plan(group),
                Details = "{}",
                DateCreated = Clock.Now.UtcDateTime
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Told.Clear();
        RestartManager();
        await Manager.RemindAsync(true);
        Assert.Equal([Anna.Id], Assert.Single(Told).UserIds);
    }

    [Fact]
    public async Task Reminder_LongAfterTheStart_IsLeftOut_AndTheOldPlanGoes()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Tonight, Charade);
        Told.Clear();

        Clock.Now += TimeSpan.FromHours(9);
        await Manager.RemindAsync(true);
        Assert.Empty(Told);
        Assert.NotNull(await GetPlanAsync(Anna));

        Clock.Now += WatchTogetherManager.ForgetPlanAfter;
        await Manager.RemindAsync();
        Assert.Null(await GetPlanAsync(Anna));
    }

    [Fact]
    public async Task Reminder_ForSomethingInAMoment_ComesAtTheStart()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Clock.Now.UtcDateTime.AddMinutes(5), Charade);
        Told.Clear();

        Assert.Equal(TimeSpan.FromMinutes(5), await Manager.RemindAsync());
        Clock.Now += TimeSpan.FromMinutes(5);
        await Manager.RemindAsync();

        Assert.Equal(2, Told.Count);
    }

    [Fact]
    public async Task HiddenOrDeletedTitle_IsNeverNamed()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Tonight, Charade);
        Hidden.Add((Ben.Id, Charade));

        var plan = await GetPlanAsync(Ben);
        Assert.Equal((null, false), (plan!.Pick, plan.IsOpen));
        await Manager.CancelPlanAsync(Anna.Id, group);
        Assert.Null(LastTold(Ben).Details.Title);

        await PlanAsync(Anna, group, Tonight, null);
        Assert.True((await GetPlanAsync(Ben))!.IsOpen);
    }

    [Theory]
    [InlineData(true, 10, false)]
    [InlineData(true, 300, false)]
    [InlineData(true, 600, true)]
    [InlineData(false, 10, true)]
    public async Task Watching_ThePlannedTitle_EndsThePlan(bool isIt, int minutesBefore, bool isLeft)
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Clock.Now.UtcDateTime.AddMinutes(minutesBefore), Charade);

        await Manager.SaveAsync(new WatchGroupSnapshot(group, new HashSet<Guid> { Anna.Id }, [isIt ? Charade : Metropolis], 0, 0, true, false, false));

        Assert.Equal(isLeft, await GetPlanAsync(Anna) is not null);
    }

    [Fact]
    public async Task OpenPlan_OutlivesWhatTheGroupWatchesBefore()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await WatchAsync(group, 0, Metropolis, Sintel);
        await PlanAsync(Anna, group, Clock.Now.UtcDateTime.AddMinutes(20), null);
        Clock.Now += TimeSpan.FromMinutes(10);

        // The same film goes on, then the next one from the queue
        await WatchAsync(group, 0, Metropolis, Sintel);
        await WatchAsync(group, 1, Metropolis, Sintel);
        Assert.NotNull(await GetPlanAsync(Anna));

        // Somebody starts something else: that is the evening
        await WatchAsync(group, 0, Charade);
        Assert.Null(await GetPlanAsync(Anna));
    }

    [Fact]
    public async Task Reminder_ReachesWhoeverWatchesSomethingElseToo()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Tonight, null);
        await Manager.ConnectAsync(Session(Ben), group);
        Told.Clear();

        Clock.Now += TimeSpan.FromHours(8) - WatchTogetherManager.RemindBefore;
        await Manager.RemindAsync();

        Assert.Equal((NotificationEvent.PlanSoon, NotificationEvent.PlanSoon), (LastTold(Anna).Event, LastTold(Ben).Event));
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(300, true)]
    public async Task PlayingTheWinnerOfAVote_EndsAnOpenPlanOnlyWhenItIsTime(int minutesBefore, bool isLeft)
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Clock.Now.UtcDateTime.AddMinutes(minutesBefore), null);
        await Manager.SuggestAsync(Anna.Id, group, new WatchPickRequest(Charade));
        await Manager.DecideAsync(Anna.Id, group, [(await Manager.GetSuggestionsAsync(Anna.Id, group))![0].Id]);

        await Manager.FinishChoiceAsync(Anna.Id, group);

        Assert.Equal(isLeft, await GetPlanAsync(Anna) is not null);
    }

    [Fact]
    public async Task KeepingTheWinnerForThePlan_LeavesThePlan()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        var soon = Clock.Now.UtcDateTime.AddMinutes(10);
        await PlanAsync(Anna, group, soon, null);
        await Manager.SuggestAsync(Anna.Id, group, new WatchPickRequest(Charade));
        await Manager.DecideAsync(Anna.Id, group, [(await Manager.GetSuggestionsAsync(Anna.Id, group))![0].Id]);

        await PlanAsync(Anna, group, soon, Charade);
        await Manager.FinishChoiceAsync(Anna.Id, group);

        Assert.Equal("Charade", (await GetPlanAsync(Ben))!.Pick!.Name);
        Assert.Empty((await Manager.GetSuggestionsAsync(Anna.Id, group))!);
    }

    [Fact]
    public async Task LastFriendLeaves_ThePlanIsCancelled()
    {
        var group = await MakeGroupAsync(Anna, Ben);
        await PlanAsync(Anna, group, Tonight, Charade);
        Told.Clear();

        await Manager.LeaveAsync(Anna.Id, group);

        Assert.Equal((NotificationEvent.PlanCancelled, NotificationKind.Plan, "Charade", Tonight), Describe(LastTold(Ben)));
        await using var context = CreateDbContext();
        Assert.Empty(context.WatchPlans);
    }

    private static (NotificationEvent Event, NotificationKind Kind, string? Title, DateTime? StartsAt) Describe(NotificationDraft draft)
        => (draft.Event, draft.Kind, draft.Details.Title, draft.Details.StartsAt);

    private IComparer<Guid> GetOrder() => Comparer<Guid>.Create((a, b) => (a.Equals(Anna.Id) ? 0 : 1).CompareTo(b.Equals(Anna.Id) ? 0 : 1));

    private NotificationDraft LastTold(User user) => Told.Last(i => i.UserIds.Contains(user.Id));

    private Task<WatchPlanResult> PlanAsync(User user, Guid group, DateTime when, Guid? film)
        => Manager.SetPlanAsync(user.Id, group, when, film is { } id ? new WatchPickRequest(id) : null);

    private Task WatchAsync(Guid group, int index, params Guid[] queue)
        => Manager.SaveAsync(new WatchGroupSnapshot(group, new HashSet<Guid> { Anna.Id }, queue, index, 0, true, false, true));

    private async Task<WatchPlanDto?> GetPlanAsync(User user) => (await Manager.GetGroupsAsync(user.Id)).Single().Plan;
}
