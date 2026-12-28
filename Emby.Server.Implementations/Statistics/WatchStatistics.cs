using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Social;
using MediaBrowser.Controller.Statistics;
using MediaBrowser.Model.Statistics;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Statistics;

/// <summary>
/// Counts from the playback history.
/// </summary>
public class WatchStatistics : IWatchStatistics
{
    private const int MyTitles = 20;
    private const int FriendTitles = 5;

    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IFriends _friends;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchStatistics"/> class.
    /// </summary>
    /// <param name="dbProvider">The database.</param>
    /// <param name="friends">Who is friends with whom.</param>
    /// <param name="userManager">The users.</param>
    /// <param name="libraryManager">The library.</param>
    /// <param name="timeProvider">The clock.</param>
    public WatchStatistics(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        IFriends friends,
        IUserManager userManager,
        ILibraryManager libraryManager,
        TimeProvider timeProvider)
    {
        _dbProvider = dbProvider;
        _friends = friends;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<StatisticsDto> GetAsync(Guid userId, StatisticsPeriod period, TimeSpan utcOffset)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime + utcOffset);
        var firstOfMonth = today.AddDays(1 - today.Day);
        DateOnly? from = period switch
        {
            StatisticsPeriod.Week => today.AddDays(-6),
            StatisticsPeriod.Month => today.AddDays(-29),
            StatisticsPeriod.Year => firstOfMonth.AddMonths(-11),
            _ => null
        };

        var people = _friends.GetFriendIds(userId).Append(userId).ToList();
        List<PlaybackHistory> entries;
        List<HiddenTitle> hidden;
        DateTime? since;
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var start = from is { } date ? DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue) - utcOffset, DateTimeKind.Utc) : DateTime.MinValue;
            entries = await context.PlaybackHistory.AsNoTracking()
                .Where(i => people.Contains(i.UserId) && i.DateStarted >= start)
                .ToListAsync().ConfigureAwait(false);
            hidden = await context.HiddenTitles.AsNoTracking().Where(i => people.Contains(i.UserId)).ToListAsync().ConfigureAwait(false);
            since = await context.PlaybackHistory.Where(i => i.UserId.Equals(userId)).MinAsync(i => (DateTime?)i.DateStarted).ConfigureAwait(false);
        }

        var byPerson = entries.ToLookup(i => i.UserId);
        var hiddenBy = hidden.ToLookup(i => i.UserId, i => i.ItemId);
        var mine = byPerson[userId].ToList();
        var comparison = people
            .Select(id => (Id: id, _userManager.GetUserById(id)?.Username))
            .Where(i => i.Username is not null)
            .Select(i => new PersonStatisticsDto(
                i.Id,
                i.Username!,
                ToMinutes(byPerson[i.Id].Sum(entry => entry.PlayedTicks)),
                i.Id.Equals(userId) ? 0 : ToMinutes(CountTogether(mine, byPerson[i.Id])),
                i.Id.Equals(userId) ? [] : GetTitles(byPerson[i.Id], hiddenBy[i.Id].ToHashSet(), userId, false)))
            .OrderByDescending(i => i.Minutes)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var isByMonth = period is StatisticsPeriod.Year or StatisticsPeriod.Ever;
        return new StatisticsDto(
            since is { } first ? DateTime.SpecifyKind(first, DateTimeKind.Utc) : null,
            isByMonth,
            GetTimes(mine, from, today, isByMonth, utcOffset),
            GetTitles(mine, hiddenBy[userId].ToHashSet(), userId, true),
            comparison);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetHiddenAsync(Guid userId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await context.HiddenTitles.Where(i => i.UserId.Equals(userId)).Select(i => i.ItemId).ToListAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task SetHiddenAsync(Guid userId, Guid itemId, bool isHidden)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var title = await context.HiddenTitles.FirstOrDefaultAsync(i => i.UserId.Equals(userId) && i.ItemId.Equals(itemId)).ConfigureAwait(false);
            if (title is null == !isHidden)
            {
                return;
            }

            if (title is null)
            {
                context.HiddenTitles.Add(new HiddenTitle { UserId = userId, ItemId = itemId });
            }
            else
            {
                context.HiddenTitles.Remove(title);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    private static int ToMinutes(long ticks) => (int)Math.Round(TimeSpan.FromTicks(ticks).TotalMinutes);

    private static List<WatchedTimeDto> GetTimes(List<PlaybackHistory> entries, DateOnly? from, DateOnly today, bool isByMonth, TimeSpan utcOffset)
    {
        DateOnly GetTime(PlaybackHistory entry)
        {
            var day = DateOnly.FromDateTime(entry.DateStarted + utcOffset);
            return isByMonth ? day.AddDays(1 - day.Day) : day;
        }

        var ticks = entries.GroupBy(GetTime).ToDictionary(i => i.Key, i => i.Sum(entry => entry.PlayedTicks));
        var last = isByMonth ? today.AddDays(1 - today.Day) : today;
        var result = new List<WatchedTimeDto>();
        for (var time = from ?? (ticks.Count > 0 ? ticks.Keys.Min() : last); time <= last; time = isByMonth ? time.AddMonths(1) : time.AddDays(1))
        {
            result.Add(new WatchedTimeDto(time, ToMinutes(ticks.GetValueOrDefault(time))));
        }

        return result;
    }

    /// <summary>
    /// Counts the time both were watching the same thing in the same group.
    /// </summary>
    private static long CountTogether(List<PlaybackHistory> mine, IEnumerable<PlaybackHistory> theirs)
    {
        var inGroups = theirs.Where(i => i.GroupId is not null).ToLookup(i => (i.GroupId, i.ItemId));
        return mine.Where(i => i.GroupId is not null).Sum(a => Math.Min(
            a.PlayedTicks,
            inGroups[(a.GroupId, a.ItemId)].Sum(b =>
            {
                // Without the pauses the end is not known exactly, so what both watched is at most what the shorter one did
                var start = a.DateStarted > b.DateStarted ? a.DateStarted : b.DateStarted;
                var endOfA = a.DateStarted.AddTicks(a.PlayedTicks);
                var endOfB = b.DateStarted.AddTicks(b.PlayedTicks);
                return Math.Max(0, ((endOfA < endOfB ? endOfA : endOfB) - start).Ticks);
            })));
    }

    private List<WatchedTitleDto> GetTitles(IEnumerable<PlaybackHistory> entries, HashSet<Guid> hidden, Guid viewerId, bool isOwn)
        => entries
            .GroupBy(i => i.SeriesId ?? i.ItemId)
            .Where(i => isOwn || !hidden.Contains(i.Key))
            .OrderByDescending(i => i.Sum(entry => entry.PlayedTicks))
            .Select(i => new WatchedTitleDto(
                i.Key,
                i.MaxBy(entry => entry.DateStarted)!.Title,
                ToMinutes(i.Sum(entry => entry.PlayedTicks)),
                _libraryManager.GetItemById<BaseItem>(i.Key, viewerId) is not null,
                hidden.Contains(i.Key)))
            .Where(i => isOwn || i.IsInLibrary)
            .Take(isOwn ? MyTitles : FriendTitles)
            .ToList();
}
