using System;

namespace MediaBrowser.Model.Requests;

/// <summary>
/// A season that can be asked for.
/// </summary>
/// <param name="Number">The number of the season.</param>
/// <param name="EpisodeCount">How many episodes it has, or null when nobody knows.</param>
/// <param name="EpisodesHere">How many of them are in the library.</param>
/// <param name="DateOut">When it started, or will start.</param>
/// <param name="State">Whether it is here, or you wait for it.</param>
public record SeasonDto(int Number, int? EpisodeCount, int EpisodesHere, DateTime? DateOut, MediaRequestState State);
