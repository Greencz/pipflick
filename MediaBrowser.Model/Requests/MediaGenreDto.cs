namespace MediaBrowser.Model.Requests;

/// <summary>
/// A genre to look through.
/// </summary>
/// <param name="Id">Its number at TMDB.</param>
/// <param name="Name">Its name.</param>
public record MediaGenreDto(int Id, string Name);
