using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// The seasons of a series that can be asked for.
/// </summary>
/// <param name="ExternalId">The number at TheTVDB.</param>
/// <param name="Title">The title.</param>
/// <param name="Year">The year it started.</param>
/// <param name="Overview">What it is about.</param>
/// <param name="PosterUrl">The address of the poster.</param>
/// <param name="IsEnded">Whether no new episodes are to be expected.</param>
/// <param name="WantsNewEpisodes">Whether you get new episodes already.</param>
/// <param name="ItemId">The series in the library, when there is something of it.</param>
/// <param name="Seasons">The seasons, the first one first.</param>
/// <param name="Minutes">How long an episode usually is, when that is known.</param>
public record SeriesSeasonsDto(
    int ExternalId,
    string Title,
    int? Year,
    string? Overview,
    string? PosterUrl,
    bool IsEnded,
    bool WantsNewEpisodes,
    Guid? ItemId,
    IReadOnlyList<SeasonDto> Seasons,
    int? Minutes = null);
