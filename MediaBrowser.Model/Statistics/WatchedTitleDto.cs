using System;

namespace MediaBrowser.Model.Statistics;

/// <summary>
/// A film or series and how long it was watched.
/// </summary>
/// <param name="ItemId">The id of the film or series.</param>
/// <param name="Title">The title, also when it is no longer in the library.</param>
/// <param name="Minutes">How long it was watched.</param>
/// <param name="IsInLibrary">Whether it can still be opened.</param>
/// <param name="IsHidden">Whether friends don't get to see it.</param>
public record WatchedTitleDto(Guid ItemId, string Title, int Minutes, bool IsInLibrary, bool IsHidden);
