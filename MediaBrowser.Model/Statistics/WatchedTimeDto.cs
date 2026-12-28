using System;

namespace MediaBrowser.Model.Statistics;

/// <summary>
/// How long you watched on one day or in one month.
/// </summary>
/// <param name="Date">The day, or the first day of the month.</param>
/// <param name="Minutes">How long.</param>
public record WatchedTimeDto(DateOnly Date, int Minutes);
