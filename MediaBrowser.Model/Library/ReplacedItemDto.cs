using System;

namespace MediaBrowser.Model.Library;

/// <summary>
/// What is here instead of a film or an episode that is gone.
/// </summary>
/// <param name="ItemId">The item that took its place, or null while the library still looks for it.</param>
public sealed record ReplacedItemDto(Guid? ItemId);
