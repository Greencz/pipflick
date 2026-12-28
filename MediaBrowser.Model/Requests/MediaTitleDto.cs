using System;
using Jellyfin.Database.Implementations.Enums;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// A film or series, whether it is here or not.
/// </summary>
/// <param name="Kind">Whether it is a film or a series.</param>
/// <param name="ExternalId">Its number at TMDB for a film or at TheTVDB for a series.</param>
/// <param name="Title">The title.</param>
/// <param name="Year">The year it came out.</param>
/// <param name="PosterUrl">The address of the poster.</param>
/// <param name="ItemId">Its place in the library, or null.</param>
public record MediaTitleDto(MediaRequestKind Kind, int ExternalId, string Title, int? Year, string? PosterUrl, Guid? ItemId = null);
