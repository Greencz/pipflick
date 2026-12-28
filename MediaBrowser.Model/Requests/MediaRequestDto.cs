using System;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// A film or series somebody asked for.
/// </summary>
/// <param name="Id">The id of the request.</param>
/// <param name="UserId">Who asked.</param>
/// <param name="UserName">The name of who asked.</param>
/// <param name="Kind">Whether it is a film or a series.</param>
/// <param name="ExternalId">The number at TMDB or TheTVDB.</param>
/// <param name="Title">The title.</param>
/// <param name="Year">The year it came out.</param>
/// <param name="PosterUrl">The address of the poster.</param>
/// <param name="Seasons">How much of a series is wanted.</param>
/// <param name="State">How far it is.</param>
/// <param name="Progress">How much of it is downloaded, from 0 to 100, or null.</param>
/// <param name="ItemId">The item in the library once it arrived.</param>
/// <param name="IsNews">Whether something happened that the one who asked has not looked at.</param>
/// <param name="DateAsked">When it was asked for.</param>
public record MediaRequestDto(
    Guid Id,
    Guid UserId,
    string UserName,
    MediaRequestKind Kind,
    int ExternalId,
    string Title,
    int? Year,
    string? PosterUrl,
    MediaRequestSeasons Seasons,
    MediaRequestState State,
    int? Progress,
    Guid? ItemId,
    bool IsNews,
    DateTime DateAsked);
