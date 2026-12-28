using System;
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
/// <param name="State">Whether you asked for it, or it is coming anyway.</param>
/// <param name="Progress">How much of it is downloaded, from 0 to 100, or null.</param>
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
    int? Progress);
