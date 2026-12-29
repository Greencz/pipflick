using System;
using System.Collections.Generic;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// Counts what each person did lately, so that nobody does it too often.
/// </summary>
/// <param name="limit">How often is fine.</param>
/// <param name="period">How long each time counts.</param>
internal sealed class RecentTries(int limit, TimeSpan period)
{
    private readonly Dictionary<Guid, Queue<DateTime>> _times = [];

    /// <summary>
    /// Whether this person has to wait.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="now">The time.</param>
    /// <returns><c>true</c> if so.</returns>
    internal bool IsBlocked(Guid userId, DateTime now)
    {
        lock (_times)
        {
            if (!_times.TryGetValue(userId, out var times))
            {
                return false;
            }

            while (times.Count > 0 && times.Peek() <= now - period)
            {
                times.Dequeue();
            }

            if (times.Count == 0)
            {
                _times.Remove(userId);
            }

            return times.Count >= limit;
        }
    }

    /// <summary>
    /// Counts one more.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="now">The time.</param>
    internal void Add(Guid userId, DateTime now)
    {
        lock (_times)
        {
            if (!_times.TryGetValue(userId, out var times))
            {
                _times[userId] = times = new Queue<DateTime>();
            }

            times.Enqueue(now);
        }
    }

    /// <summary>
    /// Counts one more, unless it is too many.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="now">The time.</param>
    /// <returns>Whether it was still fine.</returns>
    internal bool TryAdd(Guid userId, DateTime now)
    {
        lock (_times)
        {
            if (IsBlocked(userId, now))
            {
                return false;
            }

            Add(userId, now);
            return true;
        }
    }
}
