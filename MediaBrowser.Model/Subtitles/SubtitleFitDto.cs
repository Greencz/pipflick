namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// Whether one subtitle track matches the film.
/// </summary>
/// <param name="Index">The index of the track.</param>
/// <param name="State">Whether it matches.</param>
/// <param name="Milliseconds">By how much the server moved it at the start of the film, positive is later.</param>
/// <param name="Parts">In how many parts the server moved it, each by a different amount.</param>
public record SubtitleFitDto(int Index, SubtitleFitState State, int Milliseconds = 0, int Parts = 0);
