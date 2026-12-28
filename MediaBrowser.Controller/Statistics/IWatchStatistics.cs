using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Model.Statistics;

namespace MediaBrowser.Controller.Statistics;

/// <summary>
/// Counts what people watch, and compares friends.
/// </summary>
public interface IWatchStatistics
{
    /// <summary>
    /// Gets how much a user and their friends watched.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="period">How far back to count.</param>
    /// <param name="utcOffset">The time zone of the user, so that an evening counts for the right day.</param>
    /// <returns>The statistics.</returns>
    Task<StatisticsDto> GetAsync(Guid userId, StatisticsPeriod period, TimeSpan utcOffset);

    /// <summary>
    /// Gets the films and series a user keeps from their friends.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>The ids of the films and series.</returns>
    Task<IReadOnlyList<Guid>> GetHiddenAsync(Guid userId);

    /// <summary>
    /// Keeps a film or series from the friends of a user, or shows it again.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="itemId">The film or series.</param>
    /// <param name="isHidden">Whether to hide it.</param>
    /// <returns>A task.</returns>
    Task SetHiddenAsync(Guid userId, Guid itemId, bool isHidden);
}
