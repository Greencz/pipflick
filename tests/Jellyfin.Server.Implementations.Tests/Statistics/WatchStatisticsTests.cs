using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Emby.Server.Implementations.Statistics;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Social;
using MediaBrowser.Model.Statistics;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Statistics;

public sealed class WatchStatisticsTests : SqliteDbTestFixture
{
    private static readonly DateTime _now = new(2026, 12, 28, 20, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan _prague = TimeSpan.FromHours(1);

    private readonly User _me = new("me", "provider", "provider");
    private readonly User _anna = new("anna", "provider", "provider");
    private readonly User _stranger = new("stranger", "provider", "provider");
    private readonly Guid _film = Guid.NewGuid();
    private readonly Guid _series = Guid.NewGuid();
    private readonly Guid _notForMe = Guid.NewGuid();
    private readonly WatchStatistics _statistics;

    public WatchStatisticsTests()
    {
        var everyone = new[] { _me, _anna, _stranger };
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(everyone);
            context.SaveChanges();
        }

        var friends = new Mock<IFriends>();
        friends.Setup(m => m.GetFriendIds(It.IsAny<Guid>())).Returns(new HashSet<Guid>());
        friends.Setup(m => m.GetFriendIds(_me.Id)).Returns(new HashSet<Guid> { _anna.Id });
        var users = new Mock<IUserManager>();
        users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => everyone.FirstOrDefault(user => user.Id.Equals(id)));
        var library = new Mock<ILibraryManager>();
        library.Setup(m => m.GetItemById<BaseItem>(It.IsIn(_film, _series), It.IsAny<Guid>())).Returns(new Movie());
        var clock = new Mock<TimeProvider>();
        clock.Setup(m => m.GetUtcNow()).Returns(new DateTimeOffset(_now));
        _statistics = new WatchStatistics(CreateDbContextFactory(), friends.Object, users.Object, library.Object, clock.Object);
    }

    [Fact]
    public async Task Get_ComparesFriendsOnly()
    {
        Watch(_me, _film, _now.AddDays(-1), 60);
        Watch(_anna, _film, _now.AddDays(-1), 90);
        Watch(_stranger, _film, _now.AddDays(-1), 900);
        Watch(_me, _film, _now.AddDays(-20), 45);

        var week = await _statistics.GetAsync(_me.Id, StatisticsPeriod.Week, _prague);
        Assert.Equal([("anna", 90), ("me", 60)], week.People.Select(i => (i.Name, i.Minutes)));
        Assert.Equal(_now.AddDays(-20), week.CountingSince);
        var month = await _statistics.GetAsync(_me.Id, StatisticsPeriod.Month, _prague);
        Assert.Equal([("me", 105), ("anna", 90)], month.People.Select(i => (i.Name, i.Minutes)));
    }

    [Fact]
    public async Task Get_KeepsSecrets()
    {
        Watch(_anna, _film, _now.AddHours(-9), 100);
        Watch(_anna, Guid.NewGuid(), _now.AddHours(-7), 40, _series);
        Watch(_anna, Guid.NewGuid(), _now.AddHours(-6), 30, _series);
        Watch(_anna, _notForMe, _now.AddHours(-5), 50);
        var anna = (await _statistics.GetAsync(_me.Id, StatisticsPeriod.Week, _prague)).People[0];
        Assert.Equal([(_film, 100), (_series, 70)], anna.Titles.Select(i => (i.ItemId, i.Minutes)));

        await _statistics.SetHiddenAsync(_anna.Id, _film, true);
        await _statistics.SetHiddenAsync(_anna.Id, _film, true);
        anna = (await _statistics.GetAsync(_me.Id, StatisticsPeriod.Week, _prague)).People[0];
        Assert.Equal([_series], anna.Titles.Select(i => i.ItemId));
        Assert.Equal(220, anna.Minutes);

        // She herself still sees it, and can show it again
        var own = await _statistics.GetAsync(_anna.Id, StatisticsPeriod.Week, _prague);
        Assert.Equal([true, false, false], own.Titles.Select(i => i.IsHidden));
        Assert.Equal([true, true, false], own.Titles.Select(i => i.IsInLibrary));
        await _statistics.SetHiddenAsync(_anna.Id, _film, false);
        Assert.Empty(await _statistics.GetHiddenAsync(_anna.Id));
    }

    [Fact]
    public async Task Get_CountsAnEveningForItsDay()
    {
        // Half past midnight in Prague is still the day before in UTC
        Watch(_me, _film, new DateTime(2026, 12, 26, 23, 30, 0, DateTimeKind.Utc), 30);
        var week = await _statistics.GetAsync(_me.Id, StatisticsPeriod.Week, _prague);
        Assert.Equal(7, week.Times.Count);
        Assert.Equal((new DateOnly(2026, 12, 28), 0), (week.Times[^1].Date, week.Times[^1].Minutes));
        Assert.Equal((new DateOnly(2026, 12, 27), 30), (week.Times[^2].Date, week.Times[^2].Minutes));

        var year = await _statistics.GetAsync(_me.Id, StatisticsPeriod.Year, _prague);
        Assert.True(year.IsByMonth);
        Assert.Equal(12, year.Times.Count);
        Assert.Equal((new DateOnly(2026, 12, 1), 30), (year.Times[^1].Date, year.Times[^1].Minutes));
        Assert.Single((await _statistics.GetAsync(_me.Id, StatisticsPeriod.Ever, _prague)).Times);
        Assert.Null((await _statistics.GetAsync(_anna.Id, StatisticsPeriod.Ever, _prague)).CountingSince);
    }

    [Fact]
    public async Task Get_CountsWhatWasWatchedTogether()
    {
        var group = Guid.NewGuid();
        Watch(_me, _film, _now.AddHours(-5), 90, null, group);
        Watch(_anna, _film, _now.AddHours(-5).AddMinutes(30), 90, null, group);

        // The same film in the same group on another day, and the same evening alone
        Watch(_anna, _film, _now.AddDays(-2), 90, null, group);
        Watch(_me, _series, _now.AddHours(-2), 30);
        Watch(_anna, _series, _now.AddHours(-2), 30);
        var anna = (await _statistics.GetAsync(_me.Id, StatisticsPeriod.Week, _prague)).People.Single(i => i.Name == "anna");
        Assert.Equal(60, anna.MinutesTogether);
    }

    private void Watch(User user, Guid itemId, DateTime start, int minutes, Guid? seriesId = null, Guid? groupId = null)
    {
        using var context = CreateDbContext();
        context.PlaybackHistory.Add(new PlaybackHistory
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ItemId = itemId,
            SeriesId = seriesId,
            GroupId = groupId,
            Title = "Something",
            DateStarted = start,
            PlayedTicks = TimeSpan.FromMinutes(minutes).Ticks
        });
        context.SaveChanges();
    }
}
