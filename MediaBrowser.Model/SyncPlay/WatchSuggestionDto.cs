using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.SyncPlay;

/// <summary>
/// Something a group votes about.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Pick">What it is.</param>
/// <param name="SuggestedBy">Who suggested it.</param>
/// <param name="VotedBy">Who would watch it.</param>
/// <param name="CanWin">Whether everybody in the group may watch it.</param>
/// <param name="IsLeading">Whether no other one has more votes.</param>
/// <param name="IsWinner">Whether the group decided for it.</param>
public record WatchSuggestionDto(
    Guid Id,
    WatchPickDto Pick,
    Guid SuggestedBy,
    IReadOnlyList<Guid> VotedBy,
    bool CanWin,
    bool IsLeading,
    bool IsWinner);
