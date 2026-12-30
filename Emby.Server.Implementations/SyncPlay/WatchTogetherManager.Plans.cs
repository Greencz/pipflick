using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.SyncPlay;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// When a group meets: who comes, and a reminder shortly before. All times are in UTC, so a change of the clocks moves nothing.
/// </summary>
public partial class WatchTogetherManager
{
    /// <summary>
    /// How long before the start everybody is reminded.
    /// </summary>
    internal static readonly TimeSpan RemindBefore = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A reminder that is later than this helps nobody. The server can have been off.
    /// </summary>
    internal static readonly TimeSpan RemindAfter = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long after its time a plan nobody started is forgotten.
    /// </summary>
    internal static readonly TimeSpan ForgetPlanAfter = TimeSpan.FromHours(3);

    /// <summary>
    /// A change this shortly before the start reaches whoever comes in quiet hours too.
    /// </summary>
    private static readonly TimeSpan _shortNotice = TimeSpan.FromHours(3);

    /// <summary>
    /// Whoever starts the planned title this much too early does not meet again for it.
    /// </summary>
    private static readonly TimeSpan _earlyStart = TimeSpan.FromHours(6);

    private static readonly TimeSpan _furthestPlan = TimeSpan.FromDays(366);

    /// <summary>
    /// The clock of the server can be changed, so it does not sleep until the next plan.
    /// </summary>
    private static readonly TimeSpan _longestPause = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _planSignal = new(0);

    /// <inheritdoc />
    public async Task<WatchPlanResult> SetPlanAsync(Guid userId, Guid groupId, DateTime startsAt, WatchPickRequest? pick)
    {
        startsAt = startsAt.ToUniversalTime();
        if (startsAt <= Now || startsAt > Now + _furthestPlan)
        {
            return WatchPlanResult.BadTime;
        }

        var result = WatchPlanResult.NotFound;
        await ChangeAsync(userId, groupId, true, (context, group, _) => result = SetPlan(context, group, userId, startsAt, pick)).ConfigureAwait(false);
        _planSignal.Release();
        return result;
    }

    /// <inheritdoc />
    public async Task<bool> CancelPlanAsync(Guid userId, Guid groupId)
    {
        var hadPlan = false;
        await ChangeAsync(userId, groupId, true, (context, group, _) =>
        {
            hadPlan = group.Plan is not null;
            CancelPlan(context, group, userId);
        }).ConfigureAwait(false);
        return hadPlan;
    }

    /// <inheritdoc />
    public async Task<bool> AnswerPlanAsync(Guid userId, Guid groupId, bool isComing)
    {
        var hadPlan = false;
        await ChangeAsync(userId, groupId, false, (context, group, me) =>
        {
            if (group.Plan is not { } plan)
            {
                return;
            }

            hadPlan = true;
            _notifications.Withdraw(NotificationTopics.Plan(groupId), [userId]);
            if (isComing && !me.IsJoined)
            {
                me.IsJoined = true;
                _notifications.Withdraw(NotificationTopics.Group(groupId), [userId]);
            }

            var answer = plan.Answers.FirstOrDefault(i => i.UserId.Equals(userId));
            if (answer?.IsComing == isComing)
            {
                return;
            }

            SetAnswer(context, plan, userId, isComing);
            _notifications.Add(new NotificationDraft
            {
                Kind = NotificationKind.Plan,
                Event = isComing ? NotificationEvent.PlanAccepted : NotificationEvent.PlanDeclined,
                UserIds = group.Members.Where(member => member.UserId.Equals(plan.CreatedBy)).Select(member => member.UserId).ToList(),
                Topic = NotificationTopics.Answer(groupId, userId),
                ActorId = userId,
                Details = Describe(group, plan, plan.CreatedBy)
            });
        }).ConfigureAwait(false);
        return hadPlan;
    }

    /// <summary>
    /// Reminds everybody whose plan starts soon, and forgets what is over. Internal for the tests.
    /// </summary>
    /// <param name="isStart">Whether the server just started. The last reminder may not have been written down then.</param>
    /// <returns>How long there is nothing to do.</returns>
    internal Task<TimeSpan> RemindAsync(bool isStart = false)
        => WriteAsync(async context =>
        {
            var over = Now - ForgetPlanAfter;
            var groups = await WithDetails(context.WatchGroups)
                .Where(group => group.Plan != null && (group.Plan.RemindAt <= Now || group.Plan.StartsAt <= over || (isStart && group.Plan.DateReminded != null)))
                .ToListAsync()
                .ConfigureAwait(false);
            foreach (var group in groups)
            {
                var plan = group.Plan!;
                var isLate = Now > plan.StartsAt + RemindAfter;
                if (plan.RemindAt <= Now)
                {
                    plan.RemindAt = null;
                    plan.DateReminded = isLate ? null : Now;
                    // First written down, then told: after a restart in between, the people who did not hear of it are found below
                    await context.SaveChangesAsync().ConfigureAwait(false);
                    if (!isLate)
                    {
                        TellSoon(group, plan, []);
                    }
                }
                else if (isStart && !isLate && plan.DateReminded is { } reminded)
                {
                    var topic = NotificationTopics.Plan(group.Id);
                    var told = await context.UserNotifications
                        .Where(i => i.Topic == topic && i.Event == NotificationEvent.PlanSoon && i.DateCreated >= reminded)
                        .Select(i => i.UserId)
                        .ToListAsync()
                        .ConfigureAwait(false);
                    TellSoon(group, plan, told);
                }

                if (plan.StartsAt <= over)
                {
                    ForgetPlan(context, group);
                }

                await context.SaveChangesAsync().ConfigureAwait(false);
                await NotifyAsync(group).ConfigureAwait(false);
            }

            var plans = await context.WatchPlans.AsNoTracking().Select(plan => new { plan.RemindAt, plan.StartsAt }).ToListAsync().ConfigureAwait(false);
            var next = plans.Select(plan => (plan.RemindAt ?? (plan.StartsAt + ForgetPlanAfter)) - Now).Append(_longestPause).Min();
            return next > TimeSpan.Zero ? next : TimeSpan.Zero;
        });

    /// <summary>
    /// Everything that belongs to a group. A change of it needs all of that.
    /// </summary>
    private static IQueryable<WatchGroup> WithDetails(IQueryable<WatchGroup> groups)
        => groups
            .Include(group => group.Members)
            .Include(group => group.Links)
            .Include(group => group.Invitations)
            .Include(group => group.Suggestions)
            .ThenInclude(suggestion => suggestion.Votes)
            .Include(group => group.Plan)
            .ThenInclude(plan => plan!.Answers)
            .AsSplitQuery();

    private static bool IsOpen(WatchPlan plan) => plan.ItemId is null && plan.Url is null;

    private static bool? GetAnswer(WatchPlan plan, Guid userId) => plan.Answers.FirstOrDefault(i => i.UserId.Equals(userId))?.IsComing;

    private static void SetAnswer(JellyfinDbContext context, WatchPlan plan, Guid userId, bool isComing)
    {
        if (plan.Answers.FirstOrDefault(i => i.UserId.Equals(userId)) is { } answer)
        {
            answer.IsComing = isComing;
        }
        else
        {
            context.WatchPlanAnswers.Add(new WatchPlanAnswer { PlanId = plan.Id, UserId = userId, IsComing = isComing });
        }
    }

    private async Task RunPlansAsync(CancellationToken stoppingToken)
    {
        var isStart = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            var pause = _longestPause;
            try
            {
                pause = await RemindAsync(isStart).ConfigureAwait(false);
                isStart = false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not remind anybody of what they planned to watch");
                pause = TimeSpan.FromSeconds(30);
            }

            await _planSignal.WaitAsync(pause, stoppingToken).ConfigureAwait(false);
        }
    }

    private WatchPlanResult SetPlan(JellyfinDbContext context, WatchGroup group, Guid userId, DateTime startsAt, WatchPickRequest? pick)
    {
        var plan = group.Plan;
        var isSamePick = plan is not null && (pick is null ? IsOpen(plan) : IsSame(plan, pick));
        // Somebody new can make a title impossible. The time can still change, and the page says what is wrong
        if (pick is not null && !isSamePick)
        {
            if (!CanSuggest(pick, userId))
            {
                return WatchPlanResult.NotFound;
            }

            if (!CanAllWatch(pick.ItemId, group.Members))
            {
                return WatchPlanResult.NotForEverybody;
            }
        }

        var isNew = plan is null;
        var isSameTime = plan?.StartsAt == startsAt;
        if (isSamePick && isSameTime)
        {
            return WatchPlanResult.Ok;
        }

        // Whoever said yes to another time has to look again, and whoever could not come perhaps can now
        var knewIt = plan?.Answers.Where(i => i.IsComing).Select(i => i.UserId).ToHashSet() ?? [];
        if (plan is null)
        {
            plan = new WatchPlan { Id = Guid.NewGuid(), GroupId = group.Id, CreatedBy = userId };
            context.WatchPlans.Add(plan);
            group.Plan = plan;
        }

        if (!isSamePick)
        {
            Fill(plan, pick ?? new WatchPickRequest(null));
        }

        if (!isSameTime)
        {
            plan.StartsAt = startsAt;
            plan.RemindAt = startsAt - RemindBefore > Now ? startsAt - RemindBefore : startsAt;
            plan.DateReminded = null;
            context.WatchPlanAnswers.RemoveRange(plan.Answers.Where(i => !i.UserId.Equals(userId)).ToList());
            SetAnswer(context, plan, userId, true);
        }

        // Nobody shall find the old time beside the new one, also if they answered to it
        _notifications.Withdraw(NotificationTopics.Plan(group.Id), null, true);
        foreach (var member in group.Members)
        {
            // Whoever is invited hears of the group and the plan in one message, and the bell has one line about it
            if (!member.IsJoined)
            {
                _notifications.Withdraw(NotificationTopics.Group(group.Id), [member.UserId], true);
            }

            TellPlan(group, plan, isNew ? NotificationEvent.PlanMade : NotificationEvent.PlanChanged, userId, member.UserId, knewIt.Contains(member.UserId) && startsAt - Now < _shortNotice);
        }

        return WatchPlanResult.Ok;
    }

    /// <summary>
    /// Tells whoever did not say no that the group does not meet.
    /// </summary>
    private void CancelPlan(JellyfinDbContext context, WatchGroup group, Guid userId)
    {
        if (group.Plan is not { } plan)
        {
            return;
        }

        ForgetPlan(context, group);
        foreach (var member in group.Members.Where(member => GetAnswer(plan, member.UserId) != false))
        {
            TellPlan(group, plan, NotificationEvent.PlanCancelled, userId, member.UserId, GetAnswer(plan, member.UserId) == true && plan.StartsAt - Now < _shortNotice);
        }
    }

    private void ForgetPlan(JellyfinDbContext context, WatchGroup group)
    {
        if (group.Plan is { } plan)
        {
            context.WatchPlans.Remove(plan);
            _notifications.Withdraw(NotificationTopics.Plan(group.Id), null, true);
        }
    }

    /// <summary>
    /// The plan is done as soon as the group watches what it planned. Without a title that is what somebody starts
    /// when it is time, but not what goes on from before or comes next by itself.
    /// </summary>
    private void FinishPlan(JellyfinDbContext context, WatchGroup group, bool isNew)
    {
        if (group.Plan is not { } plan || plan.StartsAt - Now > _earlyStart)
        {
            return;
        }

        var isIt = IsOpen(plan)
            ? isNew && plan.StartsAt - Now <= RemindBefore
            : group.Queue.Any(id => plan.ItemId is { } planned
                ? id.Equals(planned) || (_libraryManager.GetItemById(id) is Episode episode && (episode.SeriesId.Equals(planned) || episode.SeasonId.Equals(planned)))
                : group.Links.Any(link => link.Id.Equals(id) && link.Url == plan.Url));
        if (isIt)
        {
            ForgetPlan(context, group);
        }
    }

    private void TellSoon(WatchGroup group, WatchPlan plan, List<Guid> told)
    {
        // Whoever watches with the group watches something else, or the plan would be done
        foreach (var userId in group.Members.Select(member => member.UserId).Where(id => GetAnswer(plan, id) != false && !told.Contains(id)))
        {
            // Whoever said yes wants to know, also at night. The others still have their quiet hours
            TellPlan(group, plan, NotificationEvent.PlanSoon, null, userId, GetAnswer(plan, userId) == true);
        }
    }

    private void TellPlan(WatchGroup group, WatchPlan plan, NotificationEvent what, Guid? actorId, Guid userId, bool isExpected)
        => _notifications.Add(new NotificationDraft
        {
            Kind = NotificationKind.Plan,
            Event = what,
            UserIds = [userId],
            Topic = NotificationTopics.Plan(group.Id),
            ActorId = actorId,
            IsExpected = isExpected,
            Details = Describe(group, plan, userId)
        });

    private NotificationDetails Describe(WatchGroup group, WatchPlan plan, Guid userId)
    {
        // Null for whoever may not see it
        var pick = ToDto(plan, userId);
        return new() { Title = pick?.Name, PictureId = pick?.ItemId, Place = group.Name, TargetId = group.Id, StartsAt = AsUtc(plan.StartsAt) };
    }

    private WatchPlanDto? ToPlanDto(WatchGroup group, Guid userId)
        => group.Plan is { } plan
            ? new WatchPlanDto(
                AsUtc(plan.StartsAt),
                plan.CreatedBy,
                ToDto(plan, userId),
                IsOpen(plan),
                group.Members.Select(member => member.UserId).Where(id => GetAnswer(plan, id) == true).ToList(),
                group.Members.Select(member => member.UserId).Where(id => GetAnswer(plan, id) == false).ToList())
            : null;

    private static DateTime AsUtc(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc);
}
