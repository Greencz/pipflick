using System;

namespace Emby.Server.Implementations.Requests;

/// <summary>
/// A film or series of the film database.
/// </summary>
/// <param name="ExternalId">The number to ask for it with: at TMDB for a film, at TheTVDB for a series.</param>
/// <param name="TmdbId">Its number at TMDB.</param>
/// <param name="Title">The title.</param>
/// <param name="Overview">What it is about.</param>
/// <param name="PosterUrl">The address of the poster.</param>
/// <param name="DateOut">When it came or comes out.</param>
/// <param name="Rating">What people think of it, or null when too few of them said so.</param>
public sealed record CatalogMedia(int ExternalId, int TmdbId, string Title, string? Overview, string? PosterUrl, DateTime? DateOut, double? Rating = null);
