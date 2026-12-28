namespace MediaBrowser.MediaEncoding.Subtitles.Fit;

/// <summary>
/// When something is said according to subtitles, in seconds.
/// </summary>
/// <param name="Start">The beginning.</param>
/// <param name="End">The end.</param>
public readonly record struct SpokenLine(double Start, double End);
