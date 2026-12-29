using System;
using System.Collections.Generic;

namespace Emby.Server.Implementations.SyncPlay;

/// <summary>
/// Counts the wrong codes each person tried, so that nobody can go on guessing.
/// </summary>
internal sealed class InvitationTries
{
    /// <summary>
    /// How many wrong codes are fine.
    /// </summary>
    internal const int Limit = 20;

    /// <summary>
    /// How long a wrong code counts.
    /// </summary>
    internal static readonly TimeSpan Period = TimeSpan.FromMinutes(10);

    private readonly Dictionary<Guid, Queue<DateTime>> _wrong = [];

    /// <summary>
    /// Whether this person has to wait.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="now">The time.</param>
    /// <returns><c>true</c> if so.</returns>
    internal bool IsBlocked(Guid userId, DateTime now)
    {
        lock (_wrong)
        {
            if (!_wrong.TryGetValue(userId, out var times))
            {
                return false;
            }

            while (times.Count > 0 && times.Peek() <= now - Period)
            {
                times.Dequeue();
            }

            if (times.Count == 0)
            {
                _wrong.Remove(userId);
            }

            return times.Count >= Limit;
        }
    }

    /// <summary>
    /// Remembers a wrong code.
    /// </summary>
    /// <param name="userId">The id of the user.</param>
    /// <param name="now">The time.</param>
    internal void Add(Guid userId, DateTime now)
    {
        lock (_wrong)
        {
            if (!_wrong.TryGetValue(userId, out var times))
            {
                _wrong[userId] = times = new Queue<DateTime>();
            }

            times.Enqueue(now);
        }
    }
}
