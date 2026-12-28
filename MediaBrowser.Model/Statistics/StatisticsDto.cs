using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.Statistics;

/// <summary>
/// What you and your friends watched.
/// </summary>
/// <param name="CountingSince">When you first watched something since counting began, or null.</param>
/// <param name="IsByMonth">Whether the times are months and not days.</param>
/// <param name="Times">How long you watched on each day or in each month, the oldest first.</param>
/// <param name="Titles">What you watched most.</param>
/// <param name="People">You and your friends, whoever watched most first.</param>
public record StatisticsDto(
    DateTime? CountingSince,
    bool IsByMonth,
    IReadOnlyList<WatchedTimeDto> Times,
    IReadOnlyList<WatchedTitleDto> Titles,
    IReadOnlyList<PersonStatisticsDto> People);
