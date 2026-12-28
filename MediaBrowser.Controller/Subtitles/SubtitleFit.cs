using MediaBrowser.Model.Subtitles;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// What is known about one subtitle track.
/// </summary>
/// <param name="State">Whether it matches the film.</param>
/// <param name="Correction">What the server does to it before showing it.</param>
public record SubtitleFit(SubtitleFitState State, SubtitleCorrection? Correction = null);
