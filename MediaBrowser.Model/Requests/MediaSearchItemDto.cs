using System;
using System.Collections.Generic;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// A film or series that is not in the library, or a series of which something is missing.
/// </summary>
/// <param name="Kind">Whether it is a film or a series.</param>
/// <param name="ExternalId">The number to ask for it with.</param>
/// <param name="Title">The title.</param>
/// <param name="Year">The year it came out.</param>
/// <param name="Overview">What it is about.</param>
/// <param name="PosterUrl">The address of the poster.</param>
/// <param name="SeasonCount">How many seasons a series has.</param>
/// <param name="SeasonsHere">How many seasons of it are in the library, at least in part.</param>
/// <param name="ItemId">The series in the library, when there is something of it.</param>
/// <param name="State">What became of it, when you asked for it.</param>
/// <param name="IsComing">Whether it is on its way, no matter who asked for it.</param>
/// <param name="AskedBy">The names of your friends who asked for it.</param>
/// <param name="Progress">How much of it is downloaded, from 0 to 100, or null.</param>
/// <param name="DateOut">When it comes out, for what is not out yet.</param>
/// <param name="Problem">Why it waits, when you asked for it and it does not wait for an answer.</param>
/// <param name="Rating">What people think of it, from 0 to 10, or null when too few of them said so.</param>
public record MediaSearchItemDto(
    MediaRequestKind Kind,
    int ExternalId,
    string Title,
    int? Year,
    string? Overview,
    string? PosterUrl,
    int SeasonCount,
    int SeasonsHere,
    Guid? ItemId,
    MediaRequestState State,
    bool IsComing,
    IReadOnlyList<string> AskedBy,
    int? Progress,
    DateTime? DateOut = null,
    MediaRequestProblem Problem = MediaRequestProblem.None,
    double? Rating = null);
