using System;

namespace MediaBrowser.Controller.Subtitles;

/// <summary>
/// A line of a subtitle file.
/// </summary>
/// <param name="Start">When it begins.</param>
/// <param name="End">When it ends.</param>
/// <param name="Text">What it says, with the formatting of the file.</param>
public record SubtitleLine(TimeSpan Start, TimeSpan End, string Text);
