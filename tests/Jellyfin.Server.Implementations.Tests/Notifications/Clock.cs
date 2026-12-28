using System;
using System.Threading;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

/// <summary>
/// A clock that stands still until somebody moves it. What waits for it does not have to.
/// </summary>
public sealed class Clock : TimeProvider
{
    // At noon it is not quiet
    private DateTimeOffset _now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan time) => _now += time;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Advance(dueTime);
        return base.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }
}
