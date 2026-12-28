namespace MediaBrowser.Model.Subtitles;

/// <summary>
/// How far a subtitle track is moved.
/// </summary>
/// <param name="Index">The index of the track.</param>
/// <param name="Milliseconds">By how much, positive shows them later.</param>
public record SubtitleTimingDto(int Index, int Milliseconds);
