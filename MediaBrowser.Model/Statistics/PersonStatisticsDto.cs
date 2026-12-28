using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.Statistics;

/// <summary>
/// How much you or a friend watched.
/// </summary>
/// <param name="UserId">The id of the user.</param>
/// <param name="Name">The name.</param>
/// <param name="Minutes">How long they watched, things they hide included.</param>
/// <param name="MinutesTogether">How long they watched together with you.</param>
/// <param name="Titles">What they watched most. Without what they hide, and what you may not see.</param>
public record PersonStatisticsDto(Guid UserId, string Name, int Minutes, int MinutesTogether, IReadOnlyList<WatchedTitleDto> Titles);
