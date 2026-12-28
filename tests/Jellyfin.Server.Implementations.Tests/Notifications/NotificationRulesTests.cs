using System;
using System.Linq;
using Emby.Server.Implementations.Notifications;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Notifications;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

public static class NotificationRulesTests
{
    [Theory]
    // Across midnight in Prague, which is an hour ahead of UTC in winter and two in summer
    [InlineData("2026-12-28T21:59:00Z", "Europe/Prague", false)]
    [InlineData("2026-12-28T22:00:00Z", "Europe/Prague", true)]
    [InlineData("2026-12-28T23:30:00Z", "Europe/Prague", true)]
    [InlineData("2026-12-29T06:59:00Z", "Europe/Prague", true)]
    [InlineData("2026-12-29T07:00:00Z", "Europe/Prague", false)]
    [InlineData("2026-07-01T20:59:00Z", "Europe/Prague", false)]
    [InlineData("2026-07-01T21:00:00Z", "Europe/Prague", true)]
    // At the same moment it is morning in Tokyo and afternoon in New York
    [InlineData("2026-12-28T23:30:00Z", "Asia/Tokyo", false)]
    [InlineData("2026-12-28T23:30:00Z", "America/New_York", false)]
    [InlineData("2026-12-28T14:00:00Z", "Asia/Tokyo", true)]
    // Half an hour off, and across the date line
    [InlineData("2026-12-28T17:29:00Z", "Asia/Kolkata", false)]
    [InlineData("2026-12-28T17:30:00Z", "Asia/Kolkata", true)]
    [InlineData("2026-12-28T09:00:00Z", "Pacific/Kiritimati", true)]
    public static void QuietHours_FollowTheClockOfTheDevice(string now, string zone, bool isQuiet)
        => Assert.Equal(isQuiet, NotificationRules.IsQuiet(new NotificationSettingsDto(), NotificationKind.Chat, zone, DateTimeOffset.Parse(now, null)));

    [Fact]
    public static void QuietHours_OnOneDay()
    {
        var settings = new NotificationSettingsDto { QuietFrom = new TimeOnly(13, 0), QuietTo = new TimeOnly(15, 30) };
        bool At(int hour, int minute) => NotificationRules.IsQuiet(settings, NotificationKind.Chat, "UTC", new DateTimeOffset(2026, 12, 28, hour, minute, 0, TimeSpan.Zero));
        Assert.False(At(12, 59));
        Assert.True(At(13, 0));
        Assert.True(At(15, 29));
        Assert.False(At(15, 30));
        Assert.False(At(0, 0));
    }

    [Fact]
    public static void QuietHours_CanBeOff_AndLetGroupsThrough()
    {
        var night = new DateTimeOffset(2026, 12, 28, 2, 0, 0, TimeSpan.Zero);
        Assert.True(NotificationRules.IsQuiet(new(), NotificationKind.Group, "UTC", night));
        Assert.False(NotificationRules.IsQuiet(new() { GroupsMayDisturb = true }, NotificationKind.Group, "UTC", night));
        Assert.True(NotificationRules.IsQuiet(new() { GroupsMayDisturb = true }, NotificationKind.Friend, "UTC", night));
        Assert.False(NotificationRules.IsQuiet(new() { HasQuietHours = false }, NotificationKind.Friend, "UTC", night));
        Assert.False(NotificationRules.IsQuiet(new() { QuietFrom = new(2, 0), QuietTo = new(2, 0) }, NotificationKind.Friend, "UTC", night));
        // A made-up zone is no reason to fail
        NotificationRules.IsQuiet(new(), NotificationKind.Friend, "Moon/Base", night);
    }

    [Fact]
    public static void Choices_OnlyKeepWhatWasChanged()
    {
        var all = NotificationRules.Complete(new(), false);
        Assert.DoesNotContain(all.Choices, i => NotificationRules.IsForAdministrators(i.Kind));
        Assert.Equal(new(NotificationKind.Chat, true, false), all.Choices.Single(i => i.Kind == NotificationKind.Chat));
        Assert.Empty(NotificationRules.Reduce(all).Choices);

        var changed = NotificationRules.Reduce(all with { Choices = [new(NotificationKind.Chat, true, true), new((NotificationKind)99, true, true)] });
        Assert.Equal([new(NotificationKind.Chat, true, true)], changed.Choices);
        Assert.True(NotificationRules.Complete(changed, true).Choices.Single(i => i.Kind == NotificationKind.Chat).Phone);
    }

    [Fact]
    public static void Tag_FitsPushServicesAndSaysNothing()
    {
        var tag = NotificationRules.GetTag("group:0123456789abcdef0123456789abcdef");
        Assert.Matches("^[A-Za-z0-9_-]{1,32}$", tag);
        Assert.NotEqual(tag, NotificationRules.GetTag("chat:0123456789abcdef0123456789abcdef"));
    }
}
