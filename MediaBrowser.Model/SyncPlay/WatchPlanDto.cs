using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// When a group meets to watch something, as one of them sees it.
/// </summary>
/// <param name="StartsAt">When it starts, in UTC.</param>
/// <param name="CreatedBy">Who made the plan.</param>
/// <param name="Pick">What they will watch, or null.</param>
/// <param name="IsOpen">Whether the group still has to choose a title. If not, a missing title is gone or not for this user.</param>
/// <param name="Coming">Who comes.</param>
/// <param name="NotComing">Who does not come.</param>
public record WatchPlanDto(DateTime StartsAt, Guid CreatedBy, WatchPickDto? Pick, bool IsOpen, IReadOnlyList<Guid> Coming, IReadOnlyList<Guid> NotComing);
